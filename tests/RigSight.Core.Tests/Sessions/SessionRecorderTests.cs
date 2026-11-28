// SessionRecorder の試験: 値の最小・最大・平均(AC-66)、12 時間の上限、AppExit(AC-67)、GPU の選び方(AC-85・E-45)、
// D-30 の4つの組み合わせで 120 回の取得を通した診断(AC-83)、バッテリーの割合(AC-86)、sessions.json の上限と壊れた時(9.16)。
using RigSight.Core.Catalog;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Sessions;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Sessions;

public sealed class SessionRecorderTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeClock _clock = new();
    private readonly AppPaths _paths;

    public SessionRecorderTests() => _paths = new AppPaths(_dir.Path);

    public void Dispose() => _dir.Dispose();

    private SessionRecorder NewRecorder() => new(_paths, _clock, Serilog.Core.Logger.None);

    /// <summary>1 秒ごとに n 回取得する。set は i 回目の値を入れる。</summary>
    private void Run(SessionRecorder r, Machine pc, int n, Action<int> set, Func<int, bool>? battery = null, Func<int, bool>? hot = null)
    {
        for (var i = 0; i < n; i++)
        {
            set(i);
            _clock.AdvanceSeconds(1);
            r.OnSample(pc.Batch(_clock.UtcNow), pc.Directory, battery?.Invoke(i) == true ? PowerLine.Battery : PowerLine.Ac, hot?.Invoke(i) == true);
        }
    }

    [Fact]
    public void Stop_AfterFiveMinutes_HasMinMaxAvgPerRole()
    {
        var pc = Machine.Create(8, Machine.GpuType.DesktopNvidia);
        var r = NewRecorder();
        Assert.True(r.Start("計測", isAuto: false));
        Run(r, pc, 300, i => pc.Values[pc.CpuTemperature] = i % 3 == 0 ? 50 : i % 3 == 1 ? 60 : 70);
        var saved = r.Stop(SessionEndReason.Manual);

        Assert.NotNull(saved);
        var t = saved.Values[RoleIds.CpuTemperature];
        Assert.Equal((50.0, 70.0, 60.0, 300L), (t.Min, t.Max, t.Avg, t.Count));
        Assert.Equal(300, saved.DiagCounts.Samples);
        Assert.Equal(SessionEndReason.Manual, saved.EndReason);
        Assert.Single(r.Sessions);
        Assert.Null(r.Active);
    }

    [Fact]
    public void OnSample_NullValue_NotCountedInStats()
    {
        var pc = Machine.Create(8, Machine.GpuType.DesktopNvidia);
        var r = NewRecorder();
        r.Start(null, false);
        Run(r, pc, 4, i => pc.Values[pc.CpuTemperature] = i == 0 ? null : 60);
        Assert.Equal(3, r.Stop(SessionEndReason.Manual)!.Values[RoleIds.CpuTemperature].Count);
    }

    [Fact]
    public void OnSample_TwelveHours_EndsWithTimeout()
    {
        var pc = Machine.Create(8, Machine.GpuType.DesktopNvidia);
        var r = NewRecorder();
        SessionEnded? ended = null;
        r.Ended += e => ended = e;
        var start = _clock.UtcNow;
        r.Start(null, false);

        r.OnSample(pc.Batch(start + TimeSpan.FromHours(12) - TimeSpan.FromSeconds(1)), pc.Directory, PowerLine.Ac, false);
        Assert.NotNull(r.Active);
        r.OnSample(pc.Batch(start + TimeSpan.FromHours(12)), pc.Directory, PowerLine.Ac, false);

        Assert.Null(r.Active);
        Assert.NotNull(ended);
        Assert.Equal(SessionEndReason.Timeout, ended.Reason);
        Assert.Equal(start + TimeSpan.FromHours(12), ended.Saved!.EndedAtUtc);
        Assert.Equal(1, ended.Saved.DiagCounts.Samples);
    }

    [Fact]
    public void Stop_AppExit_IsSavedAndReadBack()
    {
        var pc = Machine.Create(8, Machine.GpuType.DesktopNvidia);
        var r = NewRecorder();
        r.Start("ゲーム", false);
        Run(r, pc, 10, _ => { });
        r.Stop(SessionEndReason.AppExit);

        var text = File.ReadAllText(_paths.SessionsFile);
        Assert.DoesNotContain("percent", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"hits\"", text, StringComparison.Ordinal);
        foreach (var field in new[] { "\"id\"", "\"name\"", "\"isAuto\"", "\"startedAtUtc\"", "\"endedAtUtc\"", "\"endReason\": \"AppExit\"", "\"values\"", "\"batteryRatio\"", "\"gpu\"", "\"diagCounts\"", "\"diagnosis\"" })
        {
            Assert.Contains(field, text, StringComparison.Ordinal);
        }
        var back = NewRecorder().Sessions.Single();
        Assert.Equal("ゲーム", back.Name);
        Assert.Equal(SessionEndReason.AppExit, back.EndReason);
        Assert.Equal(DateTimeKind.Utc, back.StartedAtUtc.Kind);
        Assert.Null(back.Diagnosis); // 10 回は短すぎ
    }

    [Fact]
    public void Start_WhileRecording_IsRefused()
    {
        var r = NewRecorder();
        Assert.True(r.Start(null, false));
        Assert.False(r.Start(null, false));
        Assert.False(r.Start(null, true));
    }

    [Fact]
    public void Start_ManualDuringAuto_EndsAutoFirst()
    {
        var r = NewRecorder();
        var ends = new List<SessionEnded>();
        r.Ended += ends.Add;
        r.Start(null, true);
        _clock.AdvanceSeconds(600);
        Assert.True(r.Start("手動", false));
        Assert.Equal("手動", r.Active!.Name);
        var e = Assert.Single(ends);
        Assert.True(e.Session.IsAuto);
        Assert.Equal(SessionEndReason.Manual, e.Reason);
        Assert.NotNull(e.Saved);
    }

    [Theory]
    [InlineData(299, false)]
    [InlineData(300, true)]
    public void Stop_AutoShorterThanFiveMinutes_NotSaved(int seconds, bool saved)
    {
        var r = NewRecorder();
        r.Start(null, true);
        _clock.AdvanceSeconds(seconds);
        Assert.Equal(saved, r.Stop(SessionEndReason.AppExit) is not null);
        Assert.Equal(saved ? 1 : 0, r.Sessions.Count);
    }

    [Fact]
    public void Stop_ManualShorterThanFiveMinutes_IsSaved()
    {
        var r = NewRecorder();
        r.Start(null, false);
        _clock.AdvanceSeconds(10);
        Assert.NotNull(r.Stop(SessionEndReason.Manual));
    }

    [Fact]
    public void Start_DefaultNames_AreStartTime()
    {
        var r = NewRecorder();
        var stamp = _clock.UtcNow.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        r.Start(null, false);
        Assert.Equal(stamp, r.Active!.Name);
        r.Stop(SessionEndReason.Manual);
        r.Start(" ", true);
        Assert.Equal("自動 " + stamp, r.Active!.Name);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public void IsValidName_Length_OneToThirty(int length, bool valid)
    {
        Assert.Equal(valid, SessionRecorder.IsValidName(new string('あ', length)));
        if (!valid)
        {
            Assert.Throws<ArgumentException>(() => NewRecorder().Start(new string('あ', length), false));
        }
    }

    [Fact]
    public void Elapsed_WhileRecording_IsClockDifference()
    {
        var r = NewRecorder();
        Assert.Null(r.Elapsed);
        r.Start(null, false);
        _clock.AdvanceSeconds(90);
        Assert.Equal(TimeSpan.FromSeconds(90), r.Elapsed);
    }

    [Fact]
    public void Stop_IntegratedTwentyDiscreteEighty_ChoosesDiscrete()
    {
        // AC-85: 内蔵 20%、外付け 80% → 外付けで判定し、名前を残す
        var pc = Machine.Create(8, Machine.GpuType.IntelIntegrated, Machine.GpuType.DesktopNvidia);
        var r = NewRecorder();
        r.Start(null, false);
        Run(r, pc, 120, i =>
        {
            pc.SetGpu(0, 20, vramPct: 95);
            pc.SetGpu(1, i < 72 ? 97 : 55);
        });
        var s = r.Stop(SessionEndReason.Manual)!;

        Assert.Equal("/gpu-nvidia/0", s.Gpu!.HardwareIdentifier);
        Assert.Equal("Example GPU 8GB", s.Gpu.Name);
        Assert.Equal(new DiagCount(72, 120), s.DiagCounts.GpuAtLeast95);
        Assert.Equal(new DiagCount(0, 120), s.DiagCounts.VramAtLeast90); // 内蔵の VRAM 95% は数えない
        Assert.Equal([DiagnosisRule.GpuBound], s.Diagnosis);
    }

    [Fact]
    public void OnSample_GpuAddedByRescan_CountsPerHardwareIdAndChoosesBusier()
    {
        // E-45: 再スキャンで GPU の構成が変わっても HardwareIdentifier ごとに数える(同じ識別子は同じ GPU として合わせる)
        var before = Machine.Create(8, Machine.GpuType.DesktopNvidia);
        var after = Machine.Create(8, Machine.GpuType.LaptopNvidia, Machine.GpuType.LaptopNvidia);
        var r = NewRecorder();
        r.Start(null, false);
        Run(r, before, 60, _ => before.SetGpu(0, 40));
        Run(r, after, 60, _ =>
        {
            after.SetGpu(0, 30);
            after.SetGpu(1, 90);
        });
        var s = r.Stop(SessionEndReason.Manual)!;
        Assert.Equal("/gpu-nvidia/1", s.Gpu!.HardwareIdentifier);
        Assert.Equal(new DiagCount(0, 60), s.DiagCounts.GpuBelow85);
    }

    public static TheoryData<string, Machine.GpuType[], int> D30Machines => new()
    {
        { "6 コア + デスクトップの外付け GPU", [Machine.GpuType.DesktopNvidia], 6 },
        { "8 コア + ノートの外付け GPU", [Machine.GpuType.LaptopNvidia], 8 },
        { "内蔵 GPU だけ", [Machine.GpuType.IntelIntegrated], 8 },
        { "内蔵 + 外付け", [Machine.GpuType.IntelIntegrated, Machine.GpuType.LaptopNvidia], 6 },
    };

    private SessionRecord Session120(Machine pc, Action<int> set, Func<int, bool>? hot = null)
    {
        var r = NewRecorder();
        r.Start(null, false);
        Run(r, pc, 120, i =>
        {
            // 内蔵 + 外付けでは内蔵を低く保ち、外付けで判定させる
            if (pc.Gpus.Count > 1)
            {
                pc.SetGpu(0, 5);
            }
            set(i);
        }, hot: hot);
        return r.Stop(SessionEndReason.Manual)!;
    }

    [Theory]
    [MemberData(nameof(D30Machines))]
    public void Session120_GpuBound_HitsAt72AndMissesAt71(string machine, Machine.GpuType[] gpus, int cores)
    {
        foreach (var (n, expected) in new[] { (72, true), (71, false) })
        {
            var pc = Machine.Create(cores, gpus);
            var g = pc.Gpus.Count - 1;
            var s = Session120(pc, i =>
            {
                pc.SetGpu(g, i < n ? 95 : 94);
                pc.SetCommon(maxCoreLoad: 85, memoryLoad: 50);
            });
            Assert.True(expected == s.Diagnosis!.Contains(DiagnosisRule.GpuBound), $"{machine}: {n}/120");
            Assert.Equal(pc.Gpus[g].HardwareId, s.Gpu!.HardwareIdentifier);
        }
    }

    [Theory]
    [MemberData(nameof(D30Machines))]
    public void Session120_CpuBound_HitsWhenGpuLowAndCoreHigh(string machine, Machine.GpuType[] gpus, int cores)
    {
        // g < 85 が 72/120(60%)、c ≥ 90 が 60/120(50%) で当たり、c ≥ 90 が 59/120 なら外れる
        foreach (var (cHigh, expected) in new[] { (60, true), (59, false) })
        {
            var pc = Machine.Create(cores, gpus);
            var g = pc.Gpus.Count - 1;
            var s = Session120(pc, i =>
            {
                pc.SetGpu(g, i < 72 ? 84.9 : 85);
                pc.SetCommon(maxCoreLoad: i < cHigh ? 90 : 89.9, memoryLoad: 50);
            });
            Assert.True(expected == s.Diagnosis!.Contains(DiagnosisRule.CpuBound), $"{machine}: c {cHigh}/120");
            Assert.DoesNotContain(DiagnosisRule.Headroom, s.Diagnosis!);
        }
    }

    [Theory]
    [MemberData(nameof(D30Machines))]
    public void Session120_Headroom_HitsWhenBothLow(string machine, Machine.GpuType[] gpus, int cores)
    {
        foreach (var (cLow, expected) in new[] { (72, true), (71, false) })
        {
            var pc = Machine.Create(cores, gpus);
            var g = pc.Gpus.Count - 1;
            var s = Session120(pc, i =>
            {
                pc.SetGpu(g, 60);
                pc.SetCommon(maxCoreLoad: i < cLow ? 79.9 : 80, memoryLoad: 50);
            });
            Assert.True(expected == s.Diagnosis!.Contains(DiagnosisRule.Headroom), $"{machine}: c {cLow}/120");
        }
    }

    [Theory]
    [MemberData(nameof(D30Machines))]
    public void Session120_VramMemoryThermal_HitAtTwentyAndTenPercent(string machine, Machine.GpuType[] gpus, int cores)
    {
        foreach (var (n, expected) in new[] { (24, true), (23, false) })
        {
            var pc = Machine.Create(cores, gpus);
            var g = pc.Gpus.Count - 1;
            var s = Session120(pc, i =>
            {
                pc.SetGpu(g, 90, vramPct: i < n ? 90 : 89.9);
                pc.SetCommon(maxCoreLoad: 85, memoryLoad: i < n ? 90 : 89.9);
            }, hot: i => i < n / 2);
            Assert.True(expected == s.Diagnosis!.Contains(DiagnosisRule.VramShort), $"{machine}: VRAM {n}/120");
            Assert.True(expected == s.Diagnosis!.Contains(DiagnosisRule.MemoryShort), $"{machine}: メモリ {n}/120");
            Assert.True(expected == s.Diagnosis!.Contains(DiagnosisRule.Thermal), $"{machine}: 熱 {n / 2}/120");
        }
    }

    [Fact]
    public void Stop_NoVramTotal_SkipsVram()
    {
        // E-44
        var pc = Machine.Create(8, [Machine.GpuType.LaptopNvidia], vramTotal: false);
        var s = Session120(pc, _ => pc.SetGpu(0, 60));
        Assert.Equal(DiagCount.Zero, s.DiagCounts.VramAtLeast90);
        Assert.True(Diagnosis.Evaluate(s.DiagCounts).VramSkipped);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(9, false)]
    public void Stop_BatteryRatio_TenPercentGivesNote(int batterySamples, bool note)
    {
        var pc = Machine.Create(8, Machine.GpuType.LaptopNvidia);
        var r = NewRecorder();
        r.Start(null, false);
        Run(r, pc, 100, _ => { }, battery: i => i < batterySamples);
        var s = r.Stop(SessionEndReason.Manual)!;
        Assert.Equal(batterySamples / 100.0, s.BatteryRatio, 9);
        Assert.Equal(note, Diagnosis.Evaluate(s.DiagCounts).BatteryNote);
    }

    [Fact]
    public void Stop_Over500_DropsOldest()
    {
        var old = Enumerable.Range(0, 500).Select(i => new SessionRecord
        {
            Id = Guid.NewGuid(), Name = $"s{i}", StartedAtUtc = _clock.UtcNow, EndedAtUtc = _clock.UtcNow, EndReason = SessionEndReason.Manual,
        }).ToList();
        JsonFile.SaveAtomic(_paths.SessionsFile, old);

        var r = NewRecorder();
        Assert.Equal(500, r.Sessions.Count);
        r.Start("新しい", false);
        r.Stop(SessionEndReason.Manual);

        var back = NewRecorder().Sessions;
        Assert.Equal(500, back.Count);
        Assert.Equal("s1", back[0].Name);
        Assert.Equal("新しい", back[^1].Name);
    }

    [Fact]
    public void Constructor_BrokenFile_RenamesAndStartsEmpty()
    {
        File.WriteAllText(_paths.SessionsFile, "{");
        var r = NewRecorder();
        Assert.Empty(r.Sessions);
        Assert.NotNull(r.BrokenRenamedTo);
        Assert.StartsWith("sessions.broken-", Path.GetFileName(r.BrokenRenamedTo), StringComparison.Ordinal);
        Assert.True(File.Exists(r.BrokenRenamedTo));
        Assert.False(File.Exists(_paths.SessionsFile));
    }

    [Fact]
    public void Delete_RemovesFromListAndFile()
    {
        var r = NewRecorder();
        r.Start("a", false);
        var a = r.Stop(SessionEndReason.Manual)!;
        r.Start("b", false);
        r.Stop(SessionEndReason.Manual);
        Assert.True(r.Delete(a.Id));
        Assert.False(r.Delete(a.Id));
        Assert.Equal(["b"], NewRecorder().Sessions.Select(s => s.Name));
    }
}
