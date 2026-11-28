// セッションの記録に FPS の対象のプロセスの名前が残ることの試験。名前は作り物。
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Sessions;
using RigSight.Core.Tests.Sessions;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Fps;

public sealed class SessionFpsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeClock _clock = new();

    public void Dispose() => _dir.Dispose();

    private SessionRecord? Record(Func<int, string?> target, int n = 10)
    {
        var pc = Machine.Create(8, Machine.GpuType.DesktopNvidia);
        var r = new SessionRecorder(new AppPaths(_dir.Path), _clock, Serilog.Core.Logger.None);
        r.Start("計測", isAuto: false);
        for (var i = 0; i < n; i++)
        {
            _clock.AdvanceSeconds(1);
            r.OnSample(pc.Batch(_clock.UtcNow), pc.Directory, PowerLine.Ac, false, target(i));
        }
        return r.Stop(SessionEndReason.Manual);
    }

    [Fact]
    public void Stop_TargetChanged_KeepsTheLongestOne() =>
        Assert.Equal("ExampleGame.exe", Record(i => i < 3 ? "launcher.exe" : i < 9 ? "ExampleGame.exe" : null)!.FpsProcess);

    [Fact]
    public void Stop_NeverMeasured_FpsProcessIsNull() =>
        Assert.Null(Record(_ => null)!.FpsProcess);
}
