// AppServices の FPS の配線の試験: オンで一覧に出て対象の名前が出る、オフで消える、Dispose で取得元が止まる。
// 取得元・センサー・プロセスの一覧は作り物(名前も作り物)。本物の ETW は使わない。データは一時フォルダ。
using System.IO;
using RigSight.App.Services;
using RigSight.Core.Catalog;
using RigSight.Core.Fps;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using Serilog.Core;

namespace RigSight.App.Tests.Fps;

public sealed class FpsWiringTests : IDisposable
{
    private sealed class Clock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 10, 27, 11, 0, 0, DateTimeKind.Utc);
    }

    private sealed class Source : ISensorSource
    {
        private static readonly SensorKey Load = new("/gpu-nvidia/0/load/0");
        public IReadOnlyList<SensorInfo> Sensors { get; } =
            [new SensorInfo(Load, DeviceKind.Gpu, "Example GPU", "/gpu-nvidia/0", SensorKind.Load, "GPU Core", 0) { HardwareType = "GpuNvidia" }];
        public IReadOnlyList<DeviceStatus> Open() => [new DeviceStatus(DeviceKind.Gpu, true, null)];
        public SampleBatch Read(DateTime utcNow) => new(utcNow, new Dictionary<SensorKey, double?> { [Load] = 50 });
        public IReadOnlyList<DeviceStatus> Rescan() => Open();
        public void Dispose() { }
    }

    private sealed class Static : IStaticInfoSource
    {
        public StaticInfo Read() => StaticInfo.Empty;
        public PawnIoState ReadPawnIo() => new(true, null);
    }

    private sealed class Processes : IProcessSource
    {
        public IReadOnlyList<ProcessSample> Snapshot() => [new(1200, "ExampleGame.exe", 0, 0)];
    }

    private sealed class Feed(Clock clock) : IPresentFeed
    {
        private double _next;
        public bool Disposed { get; private set; }
        public PresentFeedState State { get; private set; }
        public string? ErrorFirstLine => null;
        public bool Start()
        {
            State = PresentFeedState.Running;
            return true;
        }
        public void Stop() => State = PresentFeedState.Stopped;
        public void Drain(List<PresentEvent> into)
        {
            var now = (clock.UtcNow - DateTime.UnixEpoch).TotalMilliseconds;
            _next = Math.Max(_next, now - 1000);
            for (; _next < now; _next += 1000.0 / 60)
            {
                into.Add(new PresentEvent(1200, _next, PresentRuntime.Dxgi));
            }
        }
        public void Dispose()
        {
            Disposed = true;
            Stop();
        }
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rigsight-tests", Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new();
    private readonly Feed _feed;
    private readonly AppServices _services;

    public FpsWiringTests()
    {
        Directory.CreateDirectory(_root);
        _feed = new Feed(_clock);
        _services = new AppServices(new AppEnvironment(new AppPaths(_root), _clock, Logger.None, new Source(), new Static(), new Processes(),
            () => new PowerSnapshot(PowerLine.Ac, false), () => _clock.UtcNow, a => a(), Presents: _feed));
        _services.StartSynchronously();
    }

    public void Dispose()
    {
        _services.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 後片付けの失敗でテストを落とさない
        }
    }

    private void Pump(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _clock.UtcNow = _clock.UtcNow.AddSeconds(1);
            _services.PumpOnce();
        }
    }

    [Fact]
    public void Fps_OnThenOff_AppearsWithTargetThenDisappears()
    {
        Assert.NotNull(_services.Fps);
        Pump(2);
        Assert.Null(_services.Catalog.Resolve(RoleIds.FpsCurrent));

        _services.Settings.Fps.Enabled = true;
        Assert.True(_services.Commit());
        Pump(2);
        Assert.NotNull(_services.Catalog.Resolve(RoleIds.FpsCurrent));
        Assert.Equal("ExampleGame.exe", _services.FpsTargetName);
        Assert.Equal(60, _services.Value(RoleIds.FpsCurrent)!.Value, 3);

        _services.Settings.Fps.Enabled = false;
        Assert.True(_services.Commit());
        Pump(1);
        Assert.Null(_services.Catalog.Resolve(RoleIds.FpsCurrent));
        Assert.Null(_services.FpsTargetName);
        Assert.Equal(PresentFeedState.Stopped, _feed.State);
    }

    [Fact]
    public void Dispose_StopsTheFeed()
    {
        _services.Settings.Fps.Enabled = true;
        _services.Commit();
        Pump(1);
        _services.Dispose();
        Assert.True(_feed.Disposed);
    }
}
