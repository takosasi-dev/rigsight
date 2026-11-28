// セッションの計数(仕様書 9.18 の条件ごとの分子と分母)から、ボトルネック診断の判定を出す静的な関数。
// 元の取得を持たずに、保存した計数だけから何度でも出し直せる(FR-85)。文は 9.18 の表と画面設計書 10 節のまま。
// 割合の比較は整数で行い、浮動小数の誤差で境目が揺れないようにする。
using System.Text.Json.Serialization;

namespace RigSight.Core.Sessions;

/// <summary>1つの条件の分子(当たった取得)と分母(値があった取得)。</summary>
public sealed record DiagCount(long Hits, long Total)
{
    public static DiagCount Zero { get; } = new(0, 0);

    /// <summary>hit が null(値なし)なら分母にも入れない。</summary>
    public DiagCount Add(bool? hit) => hit is { } h ? new(Hits + (h ? 1 : 0), Total + 1) : this;

    /// <summary>割合(%)。分母が 0 なら null。</summary>
    [JsonIgnore]
    public double? Percent => Total == 0 ? null : 100.0 * Hits / Total;

    public bool AtLeast(int percent) => Total > 0 && Hits * 100 >= (long)percent * Total;
}

/// <summary>
/// sessions.json の diagCounts。Samples はセッションの取得の回数。
/// Gpu・Vram は FR-86 で選んだ GPU の物。Hot と Battery の分母は取得の回数。
/// </summary>
public sealed record DiagCounts(
    long Samples,
    DiagCount GpuAtLeast95,
    DiagCount GpuBelow85,
    DiagCount CpuAtLeast90,
    DiagCount CpuBelow80,
    DiagCount VramAtLeast90,
    DiagCount MemoryAtLeast90,
    DiagCount Hot,
    DiagCount Battery)
{
    public static DiagCounts Empty { get; } = new(0, DiagCount.Zero, DiagCount.Zero, DiagCount.Zero, DiagCount.Zero,
        DiagCount.Zero, DiagCount.Zero, DiagCount.Zero, DiagCount.Zero);
}

public enum DiagnosisRule { GpuBound, CpuBound, VramShort, MemoryShort, Thermal, Headroom }

/// <param name="Basis">判定の基準(9.18 の条件)。</param>
/// <param name="RequiredPct">基準の割合(%)。</param>
public sealed record DiagnosisCondition(string Basis, int RequiredPct, DiagCount Count)
{
    public double? Percent => Count.Percent;
    public bool Met => Count.AtLeast(RequiredPct);
}

public sealed record DiagnosisFinding(DiagnosisRule Rule, string Conclusion, string Suggestion, IReadOnlyList<DiagnosisCondition> Conditions)
{
    public bool Hit => Conditions.All(c => c.Met);
}

/// <param name="Findings">評価した判定の全部(VRAM を飛ばしたときは VRAM の判定を含まない)。短すぎるときは空。</param>
/// <param name="Notes">画面に出す文(先頭の注意・VRAM を飛ばした事・全部外れ・短すぎ)。</param>
public sealed record DiagnosisResult(
    bool TooShort, bool BatteryNote, bool VramSkipped,
    IReadOnlyList<DiagnosisFinding> Findings, IReadOnlyList<string> Notes)
{
    public IReadOnlyList<DiagnosisFinding> Hits => [.. Findings.Where(f => f.Hit)];
    public IReadOnlyList<DiagnosisRule> HitRules => [.. Hits.Select(f => f.Rule)];
}

public static class Diagnosis
{
    public const int MinSamples = 60;

    // 取得ごとの値のしきい値(%)
    public const double GpuHighPct = 95;
    public const double GpuLowPct = 85;
    public const double CpuHighPct = 90;
    public const double CpuLowPct = 80;
    public const double VramHighPct = 90;
    public const double MemoryHighPct = 90;
    public const int BatteryNotePct = 10;

    public const string TooShortText = "短すぎるため診断しません";
    public const string NoFindingText = "目立つ偏りは見つかりませんでした";
    public const string BatteryText = "バッテリーで動いていた時間があり、性能が制限されていた可能性があります";
    public const string VramSkippedText = "VRAM の総量が取れないため、VRAM は判定していません";
    public const string DisclaimerText = "この診断は、このセッションで測った使用率・VRAM・温度の割合だけから出しています。パーツの型番やゲームごとのデータ、FPS は使っていません。設定の方向の提案で、結果を約束するものではありません。";

    public static string ConclusionOf(DiagnosisRule rule) => rule switch
    {
        DiagnosisRule.GpuBound => "GPU が上限",
        DiagnosisRule.CpuBound => "CPU が上限",
        DiagnosisRule.VramShort => "VRAM が足りない",
        DiagnosisRule.MemoryShort => "メモリが足りない",
        DiagnosisRule.Thermal => "熱",
        _ => "余裕がある",
    };

    public static string SuggestionOf(DiagnosisRule rule) => rule switch
    {
        DiagnosisRule.GpuBound => "画質の設定(影・反射・アンチエイリアス・描画解像度)を下げるか、アップスケーリング(DLSS・FSR・XeSS)を使うと効きそうです",
        DiagnosisRule.CpuBound => "描画距離・人や車の数・物理演算の設定を下げるか、裏で動いているアプリを閉じると効きそうです",
        DiagnosisRule.VramShort => "テクスチャの品質を1段下げると効きそうです",
        DiagnosisRule.MemoryShort => "裏で動いているアプリを閉じると効きそうです",
        DiagnosisRule.Thermal => "フレームレートに上限を付けるか、冷却(ファン・吸気・ノート PC なら台)を見直すと効きそうです",
        _ => "GPU にも CPU にも余裕があります。フレームレートの上限(垂直同期・ゲームの設定)がかかっているか、ゲームが軽い可能性があります",
    };

    public static DiagnosisResult Evaluate(DiagCounts counts)
    {
        if (counts.Samples < MinSamples)
        {
            return new DiagnosisResult(true, false, false, [], [TooShortText]);
        }
        var battery = counts.Battery.AtLeast(BatteryNotePct);
        var vramSkipped = counts.VramAtLeast90.Total == 0;
        var findings = new List<DiagnosisFinding>
        {
            Finding(DiagnosisRule.GpuBound, new DiagnosisCondition("g ≥ 95% の取得が 60% 以上", 60, counts.GpuAtLeast95)),
            Finding(DiagnosisRule.CpuBound,
                new DiagnosisCondition("g < 85% の取得が 60% 以上", 60, counts.GpuBelow85),
                new DiagnosisCondition("c ≥ 90% の取得が 50% 以上", 50, counts.CpuAtLeast90)),
        };
        if (!vramSkipped)
        {
            findings.Add(Finding(DiagnosisRule.VramShort, new DiagnosisCondition("v ≥ 90% の取得が 20% 以上", 20, counts.VramAtLeast90)));
        }
        findings.Add(Finding(DiagnosisRule.MemoryShort, new DiagnosisCondition("m ≥ 90% の取得が 20% 以上", 20, counts.MemoryAtLeast90)));
        findings.Add(Finding(DiagnosisRule.Thermal, new DiagnosisCondition("t の取得が 10% 以上", 10, counts.Hot)));
        findings.Add(Finding(DiagnosisRule.Headroom,
            new DiagnosisCondition("g < 85% の取得が 60% 以上", 60, counts.GpuBelow85),
            new DiagnosisCondition("c < 80% の取得が 60% 以上", 60, counts.CpuBelow80)));

        var notes = new List<string>();
        if (battery)
        {
            notes.Add(BatteryText);
        }
        if (vramSkipped)
        {
            notes.Add(VramSkippedText);
        }
        if (!findings.Any(f => f.Hit))
        {
            notes.Add(NoFindingText);
        }
        return new DiagnosisResult(false, battery, vramSkipped, findings, notes);
    }

    private static DiagnosisFinding Finding(DiagnosisRule rule, params DiagnosisCondition[] conditions) =>
        new(rule, ConclusionOf(rule), SuggestionOf(rule), conditions);
}
