// Diagnosis の試験: 9.18 の6つの判定の境目(AC-83)、短すぎ(AC-84)、バッテリーの注意(AC-86)、VRAM の総量なし(E-44)、文の禁止語(AC-87)。
using System.Text.RegularExpressions;
using RigSight.Core.Sessions;

namespace RigSight.Core.Tests.Sessions;

public sealed class DiagnosisTests
{
    private static DiagCount C(long hits, long total = 100) => new(hits, total);

    /// <summary>どの判定にも当たらない計数(取得 100 回)。</summary>
    private static DiagCounts Neutral() => new(100, C(0), C(0), C(0), C(0), C(0), C(0), C(0), C(0));

    private static DiagCounts With(string field, long hits) => field switch
    {
        "g95" => Neutral() with { GpuAtLeast95 = C(hits) },
        "g85" => Neutral() with { GpuBelow85 = C(hits) },
        "c90" => Neutral() with { CpuAtLeast90 = C(hits) },
        "c80" => Neutral() with { CpuBelow80 = C(hits) },
        "v90" => Neutral() with { VramAtLeast90 = C(hits) },
        "m90" => Neutral() with { MemoryAtLeast90 = C(hits) },
        "t" => Neutral() with { Hot = C(hits) },
        _ => throw new ArgumentException(field),
    };

    [Theory]
    [InlineData("g95", 60, DiagnosisRule.GpuBound, true)]
    [InlineData("g95", 59, DiagnosisRule.GpuBound, false)]
    [InlineData("v90", 20, DiagnosisRule.VramShort, true)]
    [InlineData("v90", 19, DiagnosisRule.VramShort, false)]
    [InlineData("m90", 20, DiagnosisRule.MemoryShort, true)]
    [InlineData("m90", 19, DiagnosisRule.MemoryShort, false)]
    [InlineData("t", 10, DiagnosisRule.Thermal, true)]
    [InlineData("t", 9, DiagnosisRule.Thermal, false)]
    public void Evaluate_SingleConditionBoundary_HitsAtExactRatio(string field, long hits, DiagnosisRule rule, bool expected)
    {
        var result = Diagnosis.Evaluate(With(field, hits));
        Assert.Equal(expected, result.HitRules.Contains(rule));
        Assert.Equal(expected ? 1 : 0, result.HitRules.Count);
    }

    [Theory]
    [InlineData(60, 50, true)]
    [InlineData(59, 50, false)]
    [InlineData(60, 49, false)]
    public void Evaluate_CpuBoundBoundary_NeedsBothConditions(long gBelow85, long cAtLeast90, bool expected)
    {
        var counts = Neutral() with { GpuBelow85 = C(gBelow85), CpuAtLeast90 = C(cAtLeast90) };
        Assert.Equal(expected, Diagnosis.Evaluate(counts).HitRules.Contains(DiagnosisRule.CpuBound));
    }

    [Theory]
    [InlineData(60, 60, true)]
    [InlineData(59, 60, false)]
    [InlineData(60, 59, false)]
    public void Evaluate_HeadroomBoundary_NeedsBothConditions(long gBelow85, long cBelow80, bool expected)
    {
        var counts = Neutral() with { GpuBelow85 = C(gBelow85), CpuBelow80 = C(cBelow80) };
        Assert.Equal(expected, Diagnosis.Evaluate(counts).HitRules.Contains(DiagnosisRule.Headroom));
    }

    [Fact]
    public void Evaluate_Finding_CarriesBasisAndPercent()
    {
        var hit = Diagnosis.Evaluate(With("g95", 72)).Hits.Single();
        Assert.Equal("GPU が上限", hit.Conclusion);
        var cond = Assert.Single(hit.Conditions);
        Assert.Equal(60, cond.RequiredPct);
        Assert.Equal(72.0, cond.Percent);
        Assert.Equal("g ≥ 95% の取得が 60% 以上", cond.Basis);
    }

    [Theory]
    [InlineData(59, true)]
    [InlineData(60, false)]
    public void Evaluate_SamplesBelow60_IsTooShort(long samples, bool tooShort)
    {
        var counts = Neutral() with { Samples = samples, GpuAtLeast95 = C(samples, samples) };
        var result = Diagnosis.Evaluate(counts);
        Assert.Equal(tooShort, result.TooShort);
        if (tooShort)
        {
            Assert.Equal(["短すぎるため診断しません"], result.Notes);
            Assert.Empty(result.Findings);
        }
        else
        {
            Assert.Contains(DiagnosisRule.GpuBound, result.HitRules);
        }
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(9, false)]
    public void Evaluate_BatteryRatio_NoteFirstAtTenPercent(long batterySamples, bool expected)
    {
        var result = Diagnosis.Evaluate(With("g95", 80) with { Battery = C(batterySamples) });
        Assert.Equal(expected, result.BatteryNote);
        Assert.Equal(expected, result.Notes.FirstOrDefault() == "バッテリーで動いていた時間があり、性能が制限されていた可能性があります");
    }

    [Fact]
    public void Evaluate_NoVramTotal_SkipsVramAndSaysSo()
    {
        var result = Diagnosis.Evaluate(Neutral() with { VramAtLeast90 = DiagCount.Zero });
        Assert.True(result.VramSkipped);
        Assert.DoesNotContain(result.Findings, f => f.Rule == DiagnosisRule.VramShort);
        Assert.Contains("VRAM の総量が取れないため、VRAM は判定していません", result.Notes);
    }

    [Fact]
    public void Evaluate_NothingHits_SaysNoFinding()
    {
        var result = Diagnosis.Evaluate(Neutral());
        Assert.Empty(result.Hits);
        Assert.Equal(["目立つ偏りは見つかりませんでした"], result.Notes);
        Assert.Equal(6, result.Findings.Count);
    }

    [Fact]
    public void Evaluate_AllTexts_HaveNoPromisesOrFpsNumbers()
    {
        var texts = new List<string>
        {
            Diagnosis.TooShortText, Diagnosis.NoFindingText, Diagnosis.BatteryText, Diagnosis.VramSkippedText, Diagnosis.DisclaimerText,
        };
        foreach (var rule in Enum.GetValues<DiagnosisRule>())
        {
            texts.Add(Diagnosis.ConclusionOf(rule));
            texts.Add(Diagnosis.SuggestionOf(rule));
        }
        texts.AddRange(Diagnosis.Evaluate(Neutral()).Findings.SelectMany(f => f.Conditions).Select(c => c.Basis));
        foreach (var t in texts)
        {
            Assert.DoesNotMatch(new Regex(@"\d\s*FPS", RegexOptions.IgnoreCase), t);
            Assert.DoesNotContain("必ず", t, StringComparison.Ordinal);
            Assert.DoesNotContain("確実に", t, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DiagCount_Add_NullSkipsDenominator()
    {
        var c = DiagCount.Zero.Add(true).Add(null).Add(false);
        Assert.Equal(new DiagCount(1, 2), c);
        Assert.Null(DiagCount.Zero.Percent);
        Assert.False(DiagCount.Zero.AtLeast(0));
    }
}
