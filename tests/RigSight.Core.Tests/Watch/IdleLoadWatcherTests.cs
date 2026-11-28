// IdleLoadWatcher の試験(AC-90・FR-91): 10 分の放置 + 60% が 5 分で1回、入力で数え直し、次は 60 分後。
using RigSight.Core.Settings;
using RigSight.Core.Tests.Sessions;
using RigSight.Core.Watch;

namespace RigSight.Core.Tests.Watch;

public sealed class IdleLoadWatcherTests
{
    private static readonly DateTime T0 = new(2026, 10, 27, 4, 0, 0, DateTimeKind.Utc);
    private readonly Machine _pc = Machine.Create(8, Machine.GpuType.DesktopNvidia);
    private readonly IdleLoadWatcher _watcher = new();

    public IdleLoadWatcherTests()
    {
        _watcher.Configure(new IdleAlertSettings { Enabled = true });
        _pc.SetGpu(0, 5);
        _pc.Values[_pc.CpuTotal] = 5;
    }

    private IdleLoadNotice? At(TimeSpan since, DateTime lastInput, IReadOnlyList<string>? names = null) =>
        _watcher.OnSample(_pc.Batch(T0 + since), _pc.Directory, lastInput, names);

    private static TimeSpan M(double minutes) => TimeSpan.FromMinutes(minutes);

    /// <summary>from から to まで 10 秒ごとに取得し、通知が出た時刻(T0 からの分)を返す。</summary>
    private List<double> Run(double fromMin, double toMin, DateTime lastInput)
    {
        var hits = new List<double>();
        for (var s = fromMin * 60; s <= toMin * 60; s += 10)
        {
            if (At(TimeSpan.FromSeconds(s), lastInput) is not null)
            {
                hits.Add(s / 60);
            }
        }
        return hits;
    }

    [Fact]
    public void OnSample_IdleTenMinutesAndCpu60ForFive_NotifiesOnceThenAfter60Minutes()
    {
        At(M(0), T0);
        _pc.Values[_pc.CpuTotal] = 60;
        // 放置 10 分から高い。5 分続いた 15 分で1回、次は 60 分あけた 75 分
        Assert.Equal([15.0, 75.0], Run(10, 80, T0));
    }

    [Fact]
    public void OnSample_InputReturns_Recounts()
    {
        _pc.Values[_pc.CpuTotal] = 60;
        Assert.Empty(Run(10, 13, T0));
        // 13 分に入力 → 放置 10 分(23 分)まで出ない
        var input = T0 + M(13);
        Assert.Empty(Run(13, 22.9, input));
        Assert.Null(At(M(22) + TimeSpan.FromSeconds(50), input));
        Assert.NotNull(At(M(23), input));
    }

    [Fact]
    public void OnSample_InputTimeJitters_StillNotifies()
    {
        // 呼び側が tick から作る入力の時刻は、取得ごとに数 ms ずれる。それを入力とみなさない
        _pc.Values[_pc.CpuTotal] = 60;
        var hits = new List<double>();
        for (var s = 600; s <= 1200; s += 10)
        {
            if (At(TimeSpan.FromSeconds(s), T0.AddMilliseconds(s % 7)) is not null)
            {
                hits.Add(s / 60.0);
            }
        }
        Assert.Equal([15.0], hits);
    }

    [Fact]
    public void OnSample_GpuHigh_AlsoCounts()
    {
        _pc.SetGpu(0, 50);
        Assert.Equal([15.0], Run(10, 20, T0));
    }

    [Fact]
    public void OnSample_LoadBelowThreshold_NeverNotifies()
    {
        _pc.Values[_pc.CpuTotal] = 49.9;
        Assert.Empty(Run(0, 60, T0));
    }

    [Fact]
    public void OnSample_Disabled_NeverNotifies()
    {
        _watcher.Configure(new IdleAlertSettings { Enabled = false });
        _pc.Values[_pc.CpuTotal] = 100;
        Assert.Empty(Run(0, 60, T0));
    }

    [Fact]
    public void OnSample_TopNames_PutsThreeInBody()
    {
        _pc.Values[_pc.CpuTotal] = 60;
        IdleLoadNotice? notice = null;
        for (var s = 600; notice is null && s <= 1200; s += 10)
        {
            notice = At(TimeSpan.FromSeconds(s), T0, ["a.exe", "b.exe", "c.exe", "d.exe"]);
        }
        Assert.NotNull(notice);
        Assert.Equal("RigSight", notice.Title);
        Assert.Equal("操作の無い間に、使用率の高い状態が 5 分続いています(CPU 使用率の上位: a.exe、b.exe、c.exe)", notice.Body);
    }
}
