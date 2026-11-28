// FpsMeter の試験: 数え方(層を1つだけ)、対象の選び方とばたつき防止、値なし、SampleHub への載せ方。
// 取得元とプロセスの一覧は作り物。プロセスの名前も作り物(ExampleGame.exe など)。
using RigSight.Core.Catalog;
using RigSight.Core.Fps;
using RigSight.Core.Model;
using RigSight.Core.Sampling;
using RigSight.Core.Settings;
using RigSight.Core.Tests.Support;
using Serilog.Core;

namespace RigSight.Core.Tests.Fps;

internal sealed class FakeFeed : IPresentFeed
{
    public List<PresentEvent> Pending { get; } = [];
    public bool CanStart { get; set; } = true;
    public int StartCount { get; private set; }
    public int StopCount { get; private set; }
    public PresentFeedState State { get; private set; }
    public string? ErrorFirstLine { get; private set; }

    public bool Start()
    {
        StartCount++;
        State = CanStart ? PresentFeedState.Running : PresentFeedState.Unavailable;
        ErrorFirstLine = CanStart ? null : "管理者として起動していません";
        return CanStart;
    }

    public void Stop()
    {
        StopCount++;
        State = PresentFeedState.Stopped;
    }

    public void Drain(List<PresentEvent> into)
    {
        into.AddRange(Pending);
        Pending.Clear();
    }

    /// <summary>from から until まで、interval ごとに1枚(until は含まない)。</summary>
    public void Frames(int pid, double fromMs, double untilMs, double intervalMs, PresentRuntime runtime = PresentRuntime.Dxgi)
    {
        for (var t = fromMs; t < untilMs - 1e-9; t += intervalMs)
        {
            Pending.Add(new PresentEvent(pid, t, runtime));
        }
    }

    public void Dispose() => Stop();
}

internal sealed class FakeProcesses : IProcessSource
{
    public List<ProcessSample> List { get; } =
    [
        new(10, "dwm.exe", 0, 0),
        new(1200, "ExampleGame.exe", 0, 0),
        new(2210, "browser.exe", 0, 0),
        new(3100, "OtherGame.exe", 0, 0),
        new(99, "RigSight.exe", 0, 0),
    ];

    public int Calls { get; private set; }

    public IReadOnlyList<ProcessSample> Snapshot()
    {
        Calls++;
        return [.. List];
    }
}

public sealed class FpsMeterTests
{
    private const int Game = 1200, Browser = 2210, Other = 3100, Dwm = 10, Self = 99;

    private readonly FakeFeed _feed = new();
    private readonly FakeProcesses _procs = new();
    private readonly FakeClock _clock = new();
    private readonly FpsMeter _meter;
    private double _t;

    public FpsMeterTests()
    {
        _meter = new FpsMeter(_feed, _procs, Logger.None, ownPid: Self);
        _meter.Configure(new FpsSettings { Enabled = true });
    }

    /// <summary>1 秒進め、その間の各プロセスの枚数(1 秒あたり)を入れて Collect する。</summary>
    private Dictionary<SensorKey, double?> Second(params (int Pid, double Fps)[] rates) => Second(PresentRuntime.Dxgi, rates);

    private Dictionary<SensorKey, double?> Second(PresentRuntime runtime, params (int Pid, double Fps)[] rates)
    {
        foreach (var (pid, fps) in rates)
        {
            _feed.Frames(pid, _t, _t + 1000, 1000 / fps, runtime);
        }
        _t += 1000;
        _clock.AdvanceSeconds(1);
        _meter.Collect(_clock.UtcNow);
        var values = new Dictionary<SensorKey, double?>();
        _meter.AddTo(values);
        return values;
    }

    private static double? Current(Dictionary<SensorKey, double?> v) => v[RoleIds.SyntheticKey(RoleIds.FpsCurrent)] is { } x ? Math.Round(x, 6) : null;
    private static double? Low(Dictionary<SensorKey, double?> v) => v[RoleIds.SyntheticKey(RoleIds.FpsLow1)];
    private static double? FrameTime(Dictionary<SensorKey, double?> v) => v[RoleIds.SyntheticKey(RoleIds.FpsFrameTime)];

    [Fact]
    public void Collect_SteadyGame_GivesFpsAndFrameTime()
    {
        var v = Second((Game, 60));
        Assert.Equal(60, Current(v));
        Assert.Equal(1000.0 / 60, FrameTime(v)!.Value, 6);
        Assert.Equal("ExampleGame.exe", _meter.TargetName);
    }

    [Fact]
    public void Collect_NoPresents_AllThreeAreNull()
    {
        var v = Second();
        Assert.Null(Current(v));
        Assert.Null(Low(v));
        Assert.Null(FrameTime(v));
        Assert.Null(_meter.TargetName);
    }

    [Theory]
    [InlineData(4, false)] // 1つ手前
    [InlineData(5, true)]  // ちょうど
    public void Collect_FewPresents_NotTargeted(double fps, bool targeted)
    {
        Second((Game, fps));
        Assert.Equal(targeted, _meter.TargetName is not null);
    }

    [Fact]
    public void Collect_DwmSelfAndExcluded_AreNeverTargets()
    {
        _meter.Configure(new FpsSettings { Enabled = true, ExcludedProcesses = ["browser"] });
        var v = Second((Dwm, 144), (Self, 120), (Browser, 100), (Game, 30));
        Assert.Equal("ExampleGame.exe", _meter.TargetName);
        Assert.Equal(30, Current(v));
    }

    [Fact]
    public void Collect_UnknownName_NotTargeted()
    {
        Second((4444, 60));
        Assert.Null(_meter.TargetName);
    }

    [Fact]
    public void Collect_DxgiAndKernel_CountsOnlyRuntime()
    {
        // 同じ1枚が DXGI と Kernel の両方に出る: DXGI だけを数える
        _feed.Frames(Game, 0, 1000, 1000.0 / 60, PresentRuntime.Kernel);
        var v = Second((Game, 60));
        Assert.Equal(60, Current(v));
    }

    [Fact]
    public void Collect_KernelOnly_CountsKernel()
    {
        // Vulkan・OpenGL の一部は Kernel の記録しか無い
        var v = Second(PresentRuntime.Kernel, (Game, 75));
        Assert.Equal(75, Current(v));
    }

    [Fact]
    public void Collect_D3D9MoreThanDxgi_CountsD3D9Only()
    {
        _feed.Frames(Game, 0, 1000, 100, PresentRuntime.Dxgi);
        var v = Second(PresentRuntime.D3D9, (Game, 50));
        Assert.Equal(50, Current(v));
    }

    [Theory]
    [InlineData(2, false)] // 1つ手前: まだ替えない
    [InlineData(3, true)]  // ちょうど: 替える
    public void Collect_ChallengerWins_SwitchesOnlyAfterStreak(int seconds, bool switched)
    {
        Second((Game, 60), (Other, 10));
        Assert.Equal("ExampleGame.exe", _meter.TargetName);
        Dictionary<SensorKey, double?> v = [];
        for (var i = 0; i < seconds; i++)
        {
            v = Second((Game, 30), (Other, 90));
        }
        Assert.Equal(switched ? "OtherGame.exe" : "ExampleGame.exe", _meter.TargetName);
        Assert.Equal(switched ? 90 : 30, Current(v));
    }

    [Fact]
    public void Collect_ChallengerInterrupted_StreakRestarts()
    {
        Second((Game, 60));
        Second((Game, 30), (Other, 90));
        Second((Game, 30), (Other, 90));
        Second((Game, 60), (Other, 10)); // ここで途切れる
        Second((Game, 30), (Other, 90));
        Second((Game, 30), (Other, 90));
        Assert.Equal("ExampleGame.exe", _meter.TargetName);
    }

    [Fact]
    public void Collect_TargetExcludedLater_SwitchesAtOnce()
    {
        Second((Game, 60), (Other, 30));
        _meter.Configure(new FpsSettings { Enabled = true, ExcludedProcesses = ["ExampleGame.exe"] });
        Second((Game, 60), (Other, 30));
        Assert.Equal("OtherGame.exe", _meter.TargetName);
    }

    [Theory]
    [InlineData(3, true)]  // ちょうど 3 秒: まだ値がある
    [InlineData(4, false)] // 3 秒を超えた: 値なし
    public void Collect_FeedGoesSilent_BecomesNullAfterStale(int silentSeconds, bool hasValue)
    {
        Second((Game, 60));
        var v = Second((Game, 60));
        for (var i = 0; i < silentSeconds; i++)
        {
            _clock.AdvanceSeconds(1);
            _meter.Collect(_clock.UtcNow);
        }
        v = [];
        _meter.AddTo(v);
        Assert.Equal(hasValue, Current(v) is not null);
    }

    [Theory]
    [InlineData(1, false)] // 60 間隔: 下位 1% は出ない
    [InlineData(2, true)]  // 120 間隔: 出る
    public void Collect_Low1_NeedsEnoughSamples(int seconds, bool hasValue)
    {
        Dictionary<SensorKey, double?> v = [];
        for (var i = 0; i < seconds; i++)
        {
            v = Second((Game, 60));
        }
        Assert.Equal(hasValue, Low(v) is not null);
    }

    [Fact]
    public void Collect_OneSlowFrameInHundreds_Low1UsesThe99thPercentile()
    {
        // 10 秒で 600 枚。うち 7 枚だけ 50 ms(1% より多い)→ p99 は 50 ms → 20 fps
        for (var s = 0; s < 10; s++)
        {
            _feed.Frames(Game, _t, _t + 1000, 1000.0 / 60);
            _t += 1000;
        }
        var times = _feed.Pending.Select(e => e.TimeMs).ToList();
        _feed.Pending.Clear();
        var shifted = new List<double>();
        var extra = 0.0;
        for (var i = 0; i < times.Count; i++)
        {
            if (i % 80 == 40)
            {
                extra += 50 - 1000.0 / 60;
            }
            shifted.Add(times[i] + extra);
        }
        _feed.Pending.AddRange(shifted.Select(t => new PresentEvent(Game, t, PresentRuntime.Dxgi)));
        _clock.AdvanceSeconds(1);
        _meter.Collect(_clock.UtcNow);
        var v = new Dictionary<SensorKey, double?>();
        _meter.AddTo(v);
        Assert.Equal(20, Low(v)!.Value, 6);
    }

    [Fact]
    public void Collect_CannotStart_StaysNullAndDoesNotRetry()
    {
        _feed.CanStart = false;
        Second();
        Second();
        Assert.Equal(1, _feed.StartCount);
        Assert.Equal(PresentFeedState.Unavailable, _meter.State);
        Assert.NotNull(_meter.ErrorFirstLine);
    }

    [Fact]
    public void Collect_TurnedOff_StopsFeedAndForgets()
    {
        Second((Game, 60));
        _meter.Configure(new FpsSettings { Enabled = false });
        _meter.Collect(_clock.UtcNow);
        Assert.Equal(1, _feed.StopCount);
        Assert.Null(_meter.TargetName);
        _meter.Configure(new FpsSettings { Enabled = true });
        Second((Game, 60));
        Assert.Equal(2, _feed.StartCount);
    }

    [Fact]
    public void Collect_NamesAreCached_NotReadEverySecond()
    {
        for (var i = 0; i < 5; i++)
        {
            Second((Game, 60));
        }
        Assert.Equal(1, _procs.Calls);
    }

    [Theory]
    [InlineData("ExampleGame.exe", "examplegame.exe", true)]
    [InlineData("ExampleGame.exe", "ExampleGame", true)]
    [InlineData("ExampleGame.exe", "Example", false)]
    [InlineData("ExampleGame", "ExampleGame.exe", false)]
    public void Matches_CaseAndExe(string name, string entry, bool expected) =>
        Assert.Equal(expected, FpsMeter.Matches(name, entry));

    [Fact]
    public void Hub_FpsOnOff_SensorsAppearAndDisappearWithoutRescan()
    {
        var source = new FakeSensorSource();
        source.Add(DeviceKind.Gpu, SensorKind.Load, "GPU Core", "/gpu-nvidia/0/load/0", 50);
        using var hub = new SampleHub(source, _clock, Logger.None, 1000);
        var meter = new FpsMeter(_feed, _procs, Logger.None, ownPid: Self);
        hub.AttachFps(meter);
        hub.OpenNow();
        var changes = 0;
        hub.SensorsChanged += () => changes++;
        var key = RoleIds.SyntheticKey(RoleIds.FpsCurrent);
        Assert.DoesNotContain(hub.Sensors, s => s.Key == key);

        meter.Configure(new FpsSettings { Enabled = true });
        _feed.Frames(Game, 0, 1000, 1000.0 / 60);
        hub.SampleOnce();
        Assert.Contains(hub.Sensors, s => s.Key == key && s.Device == DeviceKind.Gpu && s.Kind == SensorKind.FrameRate);
        Assert.Equal(60, hub.Latest!.Values[key]!.Value, 6);
        Assert.Equal(1, changes);
        Assert.Equal(0, source.RescanCount);

        meter.Configure(new FpsSettings { Enabled = false });
        hub.SampleOnce();
        Assert.DoesNotContain(hub.Sensors, s => s.Key == key);
        Assert.DoesNotContain(key, hub.Latest!.Values.Keys);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Catalog_FpsRoles_ResolveToSyntheticKeys()
    {
        var catalog = new SensorCatalog(_meter.Sensors, new Dictionary<string, string>(), new Dictionary<string, string>());
        Assert.Equal(RoleIds.SyntheticKey(RoleIds.FpsLow1), catalog.Resolve(RoleIds.FpsLow1));
        Assert.Contains(RoleIds.SyntheticKey(RoleIds.FpsFrameTime), catalog.RepresentativeKeys);
        Assert.Empty(catalog.Units(DeviceKind.Gpu));
    }
}

public sealed class FrameMathTests
{
    [Theory]
    [InlineData(new double[] { }, null)]
    [InlineData(new double[] { 5 }, null)]
    [InlineData(new double[] { 0, 10, 30 }, 15.0)]
    public void MeanInterval_Table(double[] times, double? expected) =>
        Assert.Equal(expected, FrameMath.MeanInterval(times, -1));

    [Fact]
    public void MeanInterval_OnlyAfterFrom() =>
        Assert.Equal(20, FrameMath.MeanInterval([0, 100, 120, 140], from: 50));

    [Theory]
    [InlineData(99, false)]  // 1つ手前
    [InlineData(100, true)]  // ちょうど
    public void Low1_MinSamplesBoundary(int intervals, bool hasValue)
    {
        var times = Enumerable.Range(0, intervals + 1).Select(i => i * 10.0);
        Assert.Equal(hasValue, FrameMath.Low1(times, -1, 100) is not null);
    }
}

public sealed class ExcludedNamesTests
{
    [Theory]
    [InlineData("ExampleGame.exe", true)]
    [InlineData("", false)]
    [InlineData(" lead.exe", false)]
    [InlineData(@"C:\a.exe", false)]
    [InlineData("a/b.exe", false)]
    [InlineData("tab\t.exe", false)]
    public void IsValid_Table(string name, bool expected) => Assert.Equal(expected, ExcludedNames.IsValid(name));

    [Fact]
    public void IsValid_LengthBoundary()
    {
        Assert.True(ExcludedNames.IsValid(new string('a', ExcludedNames.MaxLength)));
        Assert.False(ExcludedNames.IsValid(new string('a', ExcludedNames.MaxLength + 1)));
    }

    [Fact]
    public void Parse_TrimsDedupesAndCaps()
    {
        var text = string.Join("\n", Enumerable.Range(0, 40).Select(i => $"game{i}.exe")) + "\r\nGAME0.exe, ,bad/name";
        var (names, dropped) = ExcludedNames.Parse(text);
        Assert.Equal(FpsSettings.MaxExcluded, names.Count);
        Assert.Equal(8 + 2, dropped);
    }

    [Fact]
    public void Normalize_NullFpsAndBadNames_Fixed()
    {
        var s = new AppSettings { Fps = null! };
        SettingsValidator.Normalize(s);
        Assert.NotNull(s.Fps);
        Assert.False(s.Fps.Enabled);

        s.Fps.ExcludedProcesses = ["a.exe", "A.EXE", "x\\y.exe"];
        var w = SettingsValidator.Normalize(s);
        Assert.Equal(["a.exe"], s.Fps.ExcludedProcesses);
        Assert.Contains(w, x => x.Contains("fps.excludedProcesses", StringComparison.Ordinal));
    }

    [Fact]
    public void Normalize_FpsRolesInRepresentativesAndRefs_AreKnown()
    {
        Assert.True(SettingsValidator.IsValidRef(RoleIds.FpsCurrent, allowList: false));
        Assert.True(SettingsValidator.IsValidRef("rigsight:" + RoleIds.FpsLow1, allowList: false));
    }
}
