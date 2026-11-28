// AutoSessionWatcher の試験(AC-89・FR-90・E-46): 始め(119 秒と 120 秒)、終わり(180 秒)、5 分未満は保存しない、手動との関係、スリープ。
using RigSight.Core.Infra;
using RigSight.Core.Sessions;
using RigSight.Core.Settings;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Sessions;

public sealed class AutoSessionWatcherTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeClock _clock = new();
    private readonly SessionRecorder _recorder;
    private readonly AutoSessionWatcher _watcher;
    private readonly Machine _pc = Machine.Create(8, Machine.GpuType.IntelIntegrated, Machine.GpuType.DesktopNvidia);

    public AutoSessionWatcherTests()
    {
        _recorder = new SessionRecorder(new AppPaths(_dir.Path), _clock, Serilog.Core.Logger.None);
        _watcher = new AutoSessionWatcher(_recorder);
        _watcher.Configure(new AutoSessionSettings());
        _pc.SetGpu(0, 10);
    }

    public void Dispose() => _dir.Dispose();

    /// <summary>外付け GPU の使用率を load にして、1 秒ごとに seconds 回取得する。</summary>
    private void Feed(double load, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _pc.SetGpu(1, load);
            _watcher.OnSample(_pc.Batch(_clock.UtcNow), _pc.Directory);
            _clock.AdvanceSeconds(1);
        }
    }

    [Fact]
    public void OnSample_80PercentFor119Seconds_DoesNotStart_120Starts()
    {
        Feed(80, 120); // 0 秒〜119 秒の取得
        Assert.Null(_recorder.Active);
        Feed(80, 1);   // 120 秒
        var active = Assert.IsType<ActiveSession>(_recorder.Active);
        Assert.True(active.IsAuto);
        Assert.StartsWith("自動 ", active.Name, StringComparison.Ordinal);
        Assert.Equal("/gpu-nvidia/0", _watcher.ActiveGpu);
    }

    [Fact]
    public void OnSample_Below30For180Seconds_EndsAndSaves()
    {
        Feed(80, 121);
        Feed(90, 300);
        Feed(29.9, 180); // 低い状態の 0 秒〜179 秒
        Assert.NotNull(_recorder.Active);
        Feed(29.9, 1);   // 180 秒
        Assert.Null(_recorder.Active);
        var s = Assert.Single(_recorder.Sessions);
        Assert.Equal(SessionEndReason.AutoEnd, s.EndReason);
        Assert.True(s.IsAuto);
    }

    [Fact]
    public void OnSample_AutoSessionOfFourMinutes_NotSaved()
    {
        Feed(80, 121);
        Feed(80, 59);
        Feed(10, 181); // 開始から 240 秒で終わる
        Assert.Null(_recorder.Active);
        Assert.Empty(_recorder.Sessions);
    }

    [Fact]
    public void OnSample_OtherGpuLow_DoesNotEnd()
    {
        // 「使っている GPU」は始めの条件を満たした外付け。内蔵が 10% のままでも終わらない
        Feed(80, 121);
        Feed(50, 400);
        Assert.NotNull(_recorder.Active);
    }

    [Fact]
    public void OnSample_DuringManual_DoesNotStart()
    {
        _recorder.Start("手動", isAuto: false);
        Feed(95, 400);
        Assert.False(_recorder.Active!.IsAuto);
        Assert.Equal("手動", _recorder.Active.Name);
    }

    [Fact]
    public void Start_ManualDuringAuto_EndsAutoAndWatcherLeavesManual()
    {
        Feed(80, 121);
        Feed(80, 300);
        Assert.True(_recorder.Start("手動", isAuto: false));
        var auto = Assert.Single(_recorder.Sessions);
        Assert.True(auto.IsAuto);
        Feed(5, 400);
        Assert.Equal("手動", _recorder.Active!.Name);
        Assert.Null(_watcher.ActiveGpu);
    }

    [Fact]
    public void OnSample_SleepGap_RecountsEndCondition()
    {
        // E-46: スリープの間は数えない。復帰後に 180 秒続いたら終える
        Feed(80, 121);
        Feed(80, 400);
        Feed(10, 100);
        _clock.Advance(TimeSpan.FromHours(1));
        Feed(10, 180);
        Assert.NotNull(_recorder.Active);
        Feed(10, 1);
        Assert.Null(_recorder.Active);
    }

    [Fact]
    public void OnSample_Disabled_NeverStarts()
    {
        _watcher.Configure(new AutoSessionSettings { Enabled = false });
        Feed(100, 300);
        Assert.Null(_recorder.Active);
    }

    [Fact]
    public void OnSample_ValueMissing_RestartsCount()
    {
        Feed(80, 100);
        _pc.SetGpu(1, null);
        _watcher.OnSample(_pc.Batch(_clock.UtcNow), _pc.Directory);
        _clock.AdvanceSeconds(1);
        Feed(80, 100);
        Assert.Null(_recorder.Active);
    }
}
