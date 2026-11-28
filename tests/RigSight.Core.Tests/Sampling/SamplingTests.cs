// SampleHub と RingBufferStore の試験(AC-1〜AC-5、FR-6)。スレッドを使うのは最後の2つだけ。
using NSubstitute;
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Sampling;
using RigSight.Core.Tests.Support;
using Serilog.Core;

namespace RigSight.Core.Tests.Sampling;

public sealed class SampleHubTests
{
    private static SampleHub Hub(ISensorSource source, int intervalMs = 1000) =>
        new(source, new FakeClock(), Logger.None, intervalMs);

    private static SampleHub OpenedHub(FakeSensorSource source, int intervalMs = 1000)
    {
        var hub = Hub(source, intervalMs);
        hub.OpenNow();
        return hub;
    }

    [Fact]
    public void SampleOnce_OneDeviceFailsToOpen_OthersStillArrive()
    {
        // AC-1
        var source = FakeSensorSource.RealDesktop();
        source.FailOpen.Add(DeviceKind.Gpu);
        using var hub = OpenedHub(source);
        var gpu = Assert.Single(hub.Statuses, s => !s.Opened);
        Assert.Equal(DeviceKind.Gpu, gpu.Device);
        Assert.StartsWith("InvalidOperationException", gpu.ErrorFirstLine);
        hub.SampleOnce();
        Assert.Equal(50, hub.Latest!.Values[new("/intelcpu/0/load/0")]);
        Assert.Equal(76, hub.Latest.Values[new("/ram/load/0")]);
        Assert.DoesNotContain(new SensorKey("/gpu-nvidia/0/load/0"), hub.Latest.Values.Keys);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(null)]
    public void SampleOnce_NonFiniteOrNull_BecomesNull(double? raw)
    {
        // AC-2: 元が掃除していなくても SampleBatch では null
        var key = new SensorKey("/intelcpu/0/temperature/10");
        var source = Substitute.For<ISensorSource>();
        source.Open().Returns([new DeviceStatus(DeviceKind.Cpu, true, null)]);
        source.Sensors.Returns([new SensorInfo(key, DeviceKind.Cpu, "CPU", "/intelcpu/0", SensorKind.Temperature, "CPU Package", 10)]);
        source.Read(Arg.Any<DateTime>()).Returns(c => new SampleBatch(c.Arg<DateTime>(), new Dictionary<SensorKey, double?> { [key] = raw }));
        using var hub = Hub(source);
        hub.OpenNow();
        hub.SampleOnce();
        Assert.True(hub.Latest!.Values.ContainsKey(key));
        Assert.Null(hub.Latest.Values[key]);
    }

    [Fact]
    public void SampleOnce_AtClockTime_BatchUsesClock()
    {
        var clock = new FakeClock(new DateTime(2026, 11, 28, 1, 2, 3, DateTimeKind.Utc));
        using var hub = new SampleHub(FakeSensorSource.RealDesktop(), clock, Logger.None, 1000);
        hub.OpenNow();
        hub.SampleOnce();
        Assert.Equal(clock.UtcNow, hub.Latest!.UtcAt);
    }

    [Theory]
    [InlineData(600, true)]
    [InlineData(501, true)]
    [InlineData(500, false)]   // ちょうど 50% は間に合っている
    [InlineData(400, false)]
    public void Health_SixtySamples_LateAboveHalfInterval(double elapsedMs, bool late)
    {
        // AC-3
        using var hub = OpenedHub(FakeSensorSource.RealDesktop());
        for (var i = 0; i < 59; i++)
        {
            hub.SampleOnce(elapsedMs);
        }
        Assert.False(hub.Health.Late);   // 窓が埋まるまでは出さない
        hub.SampleOnce(elapsedMs);
        Assert.Equal(late, hub.Health.Late);
        Assert.Equal(elapsedMs, hub.Health.P95Ms);
        Assert.Equal(1000, hub.Health.IntervalMs);
    }

    [Fact]
    public void Health_SlowThenFast_StartsAndEndsOnceEach()
    {
        // AC-3: 60% を 60 回で間に合わない状態、40% を 60 回で解ける
        using var hub = OpenedHub(FakeSensorSource.RealDesktop());
        var events = new List<SamplingHealth>();
        hub.HealthChanged += events.Add;
        for (var i = 0; i < 60; i++)
        {
            hub.SampleOnce(600);
        }
        Assert.True(hub.Health.Late);
        Assert.Single(events);
        Assert.Equal("取得が間に合っていません(p95 600 ms / 間隔 1000 ms)", events[0].Message);
        for (var i = 0; i < 60; i++)
        {
            hub.SampleOnce(400);
        }
        Assert.False(hub.Health.Late);
        Assert.Equal(2, events.Count);
        Assert.False(events[1].Late);
        Assert.Equal(1000, hub.IntervalMs);   // 間隔は勝手に変えない
    }

    [Fact]
    public void Health_IntervalChanged_UsesNewIntervalForThreshold()
    {
        using var hub = OpenedHub(FakeSensorSource.RealDesktop());
        for (var i = 0; i < 60; i++)
        {
            hub.SampleOnce(200);
        }
        Assert.False(hub.Health.Late);
        hub.SetInterval(250);
        hub.SampleOnce(200);
        Assert.True(hub.Health.Late);
        Assert.Equal(250, hub.Health.IntervalMs);
    }

    [Fact]
    public void NotifyResumed_NextTwoSamples_ReachNoSubscriber()
    {
        // AC-5: リングバッファ・ログ・アラートはどれも SampleArrived から受ける
        var clock = new FakeClock();
        using var hub = new SampleHub(FakeSensorSource.RealDesktop(), clock, Logger.None, 1000);
        hub.OpenNow();
        var store = new RingBufferStore(1000);
        var arrived = new List<SampleBatch>();
        hub.SampleArrived += store.Append;
        hub.SampleArrived += arrived.Add;
        hub.SampleOnce();
        var before = hub.Latest;

        hub.NotifyResumed();
        clock.AdvanceSeconds(1);
        hub.SampleOnce();
        clock.AdvanceSeconds(1);
        hub.SampleOnce();
        Assert.Single(arrived);
        Assert.Same(before, hub.Latest);
        Assert.Single(store.Snapshot(new("/intelcpu/0/load/0"), 600));

        clock.AdvanceSeconds(1);
        hub.SampleOnce();
        Assert.Equal(2, arrived.Count);
        Assert.Equal(clock.UtcNow, hub.Latest!.UtcAt);
        Assert.Equal(2, store.Snapshot(new("/intelcpu/0/load/0"), 600).Count);
    }

    [Fact]
    public void NotifyResumed_SkippedSamples_DoNotCountForHealth()
    {
        using var hub = OpenedHub(FakeSensorSource.RealDesktop());
        for (var i = 0; i < 59; i++)
        {
            hub.SampleOnce(600);
        }
        hub.NotifyResumed();
        hub.SampleOnce(600);
        hub.SampleOnce(600);
        Assert.False(hub.Health.Late);
        hub.SampleOnce(600);
        Assert.True(hub.Health.Late);
    }

    [Fact]
    public void SampleOnce_Synthetics_InSensorsAndValues()
    {
        using var hub = OpenedHub(FakeSensorSource.RealDesktop(cores: 2));
        Assert.Contains(hub.Sensors, s => s.Key == RoleIds.SyntheticKey(RoleIds.CpuClock));
        Assert.Contains(hub.Sensors, s => s.Key == RoleIds.SyntheticKey(RoleIds.CpuMaxCoreLoad));
        Assert.DoesNotContain(hub.Sensors, s => s.Key == RoleIds.SyntheticKey(RoleIds.StorageFirstTemperature));
        hub.SampleOnce();
        Assert.Equal(4215, hub.Latest!.Values[RoleIds.SyntheticKey(RoleIds.CpuClock)]);
        Assert.Equal(55, hub.Latest.Values[RoleIds.SyntheticKey(RoleIds.CpuMaxCoreLoad)]);
    }

    [Fact]
    public void RequestRescan_NextSample_RescansAndRebuildsSensors()
    {
        // FR-6
        var source = FakeSensorSource.RealDesktop();
        using var hub = OpenedHub(source);
        var changed = 0;
        hub.SensorsChanged += () => changed++;
        var added = source.Add(DeviceKind.Storage, SensorKind.Temperature, "Temperature", "/nvme/0/temperature/0", 40,
            "SSD", "/nvme/0", "Storage");
        Assert.DoesNotContain(hub.Sensors, s => s.Key == added);   // 一覧は Open のときの写し

        hub.RequestRescan();
        hub.SampleOnce();
        Assert.Equal(1, source.RescanCount);
        Assert.Equal(1, changed);
        Assert.Contains(hub.Sensors, s => s.Key == added);
        Assert.Equal(40, hub.Latest!.Values[RoleIds.SyntheticKey(RoleIds.StorageFirstTemperature)]);

        hub.SampleOnce();
        Assert.Equal(1, source.RescanCount);
    }

    [Fact]
    public void OpenNow_RaisesSensorsChanged()
    {
        using var hub = Hub(FakeSensorSource.RealDesktop());
        var changed = 0;
        hub.SensorsChanged += () => changed++;
        hub.OpenNow();
        Assert.Equal(1, changed);
        Assert.NotEmpty(hub.Sensors);
        Assert.Equal(5, hub.Statuses.Count);
    }

    [Fact]
    public void SampleArrived_SubscriberThrows_OthersStillReceive()
    {
        using var hub = OpenedHub(FakeSensorSource.RealDesktop());
        var received = 0;
        hub.SampleArrived += _ => throw new InvalidOperationException("購読者の失敗");
        hub.SampleArrived += _ => received++;
        hub.SensorsChanged += () => throw new InvalidOperationException("購読者の失敗");
        hub.SampleOnce();
        hub.RequestRescan();
        hub.SampleOnce();
        Assert.Equal(2, received);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(750)]
    [InlineData(10000)]
    public void SetInterval_NotAllowed_Throws(int ms)
    {
        using var hub = Hub(FakeSensorSource.RealDesktop());
        Assert.Throws<ArgumentOutOfRangeException>(() => hub.SetInterval(ms));
        Assert.Throws<ArgumentOutOfRangeException>(() => Hub(FakeSensorSource.RealDesktop(), ms));
    }

    [Fact]
    public void Start_RealThread_DeliversSamplesAndStops()
    {
        var source = FakeSensorSource.RealDesktop();
        var hub = Hub(source, 250);
        using var got = new ManualResetEventSlim();
        var count = 0;
        hub.SampleArrived += _ =>
        {
            if (Interlocked.Increment(ref count) >= 2)
            {
                got.Set();
            }
        };
        hub.Start();
        hub.SetInterval(250);
        Assert.True(got.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "取得が届きませんでした");
        Assert.Equal(1, source.OpenCount);
        Assert.Throws<InvalidOperationException>(hub.Start);
        hub.Dispose();
        var after = Volatile.Read(ref count);
        Thread.Sleep(600);
        Assert.Equal(after, Volatile.Read(ref count));
        hub.Dispose();
    }

    [Fact]
    public void SetInterval_WhileRunning_TakesEffectWithoutWaitingOldPeriod()
    {
        // FR-4: 5000 ms で動かしてから 250 ms にすると、5 秒待たずに次の取得が来る
        using var hub = Hub(FakeSensorSource.RealDesktop(), 5000);
        using var first = new ManualResetEventSlim();
        using var more = new ManualResetEventSlim();
        var count = 0;
        hub.SampleArrived += _ =>
        {
            var n = Interlocked.Increment(ref count);
            if (n == 1)
            {
                first.Set();
            }
            else if (n >= 3)
            {
                more.Set();
            }
        };
        hub.Start();
        Assert.True(first.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        hub.SetInterval(250);
        Assert.True(more.Wait(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken), "新しい間隔で取得が来ませんでした");
    }

    [Fact]
    public void Dispose_FromSamplingThread_DoesNotHang()
    {
        var hub = Hub(FakeSensorSource.RealDesktop(), 250);
        using var done = new ManualResetEventSlim();
        hub.SampleArrived += _ =>
        {
            hub.Dispose();
            done.Set();
        };
        hub.Start();
        Assert.True(done.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }
}

public sealed class RingBufferStoreTests
{
    private static readonly SensorKey A = new("/intelcpu/0/temperature/10");
    private static readonly SensorKey B = new("/intelcpu/0/load/0");
    private static readonly DateTime T0 = new(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc);

    private static SampleBatch Batch(int second, double? a, double? b = 1) =>
        new(T0.AddSeconds(second), new Dictionary<SensorKey, double?> { [A] = a, [B] = b });

    [Theory]
    [InlineData(250, 2400)]
    [InlineData(500, 1200)]
    [InlineData(1000, 600)]
    [InlineData(2000, 300)]
    [InlineData(5000, 120)]
    public void Capacity_Interval_IsCeil600SecondsOverInterval(int intervalMs, int expected)
    {
        // AC-4
        Assert.Equal(expected, new RingBufferStore(intervalMs).Capacity);
        var store = new RingBufferStore(1000);
        store.Reset(intervalMs);
        Assert.Equal(expected, store.Capacity);
    }

    [Fact]
    public void Append_BeyondCapacity_KeepsNewestInOrder()
    {
        var store = new RingBufferStore(5000);
        for (var i = 0; i < 125; i++)
        {
            store.Append(Batch(i * 5, i));
        }
        var points = store.Snapshot(A, 600);
        Assert.Equal(120, points.Count);
        Assert.Equal(5, points[0].Value);
        Assert.Equal(124, points[^1].Value);
        Assert.Equal(T0.AddSeconds(124 * 5), points[^1].UtcAt);
    }

    [Theory]
    [InlineData(60, 60)]
    [InlineData(300, 100)]   // 点が足りなければある分だけ
    [InlineData(0, 0)]
    public void Snapshot_Seconds_ReturnsLatestPoints(int seconds, int expected)
    {
        var store = new RingBufferStore(1000);
        for (var i = 0; i < 100; i++)
        {
            store.Append(Batch(i, i));
        }
        var points = store.Snapshot(A, seconds);
        Assert.Equal(expected, points.Count);
        if (expected > 0)
        {
            Assert.Equal(99, points[^1].Value);
            Assert.Equal(100 - expected, points[0].Value);
        }
    }

    [Fact]
    public void Snapshot_UnknownKey_IsEmpty() =>
        Assert.Empty(new RingBufferStore(1000).Snapshot(A, 60));

    [Fact]
    public void Stats_NoValueSamples_AreLeftOutButKeptAsPoints()
    {
        var store = new RingBufferStore(1000);
        store.Append(Batch(0, 50));
        store.Append(Batch(1, null));
        store.Append(Batch(2, 70));
        store.Append(Batch(3, double.NaN));
        Assert.Equal(new SensorStats(50, 70, 60, 2), store.Stats(A));
        Assert.Equal([50, null, 70, null], store.Snapshot(A, 600).Select(p => p.Value));
    }

    [Fact]
    public void Stats_OnlyNoValue_IsNull()
    {
        var store = new RingBufferStore(1000);
        store.Append(Batch(0, null));
        Assert.Null(store.Stats(A));
        Assert.Null(store.Stats(new SensorKey("/none")));
    }

    [Fact]
    public void ResetStats_ClearsAllSensorsKeepsPoints()
    {
        // FR-15
        var store = new RingBufferStore(1000);
        store.Append(Batch(0, 50, 10));
        store.ResetStats();
        Assert.Null(store.Stats(A));
        Assert.Null(store.Stats(B));
        Assert.Single(store.Snapshot(A, 600));
        store.Append(Batch(1, 80, 10));
        Assert.Equal(new SensorStats(80, 80, 80, 1), store.Stats(A));
    }

    [Fact]
    public void Reset_NewInterval_DropsPointsKeepsStats()
    {
        // FR-4・E-26: グラフは空から。最小・最大・平均は起動からの値のまま
        var store = new RingBufferStore(1000);
        store.Append(Batch(0, 50));
        store.Reset(250);
        Assert.Empty(store.Snapshot(A, 600));
        Assert.Equal(new SensorStats(50, 50, 50, 1), store.Stats(A));
        for (var i = 0; i < 2500; i++)
        {
            store.Append(Batch(i, i));
        }
        Assert.Equal(2400, store.Snapshot(A, 600).Count);
        Assert.Equal(240, store.Snapshot(A, 60).Count);
    }

    [Fact]
    public void KeepOnly_GoneSensor_IsDropped()
    {
        // FR-6
        var store = new RingBufferStore(1000);
        store.Append(Batch(0, 50, 10));
        store.KeepOnly([B]);
        Assert.Empty(store.Snapshot(A, 600));
        Assert.Null(store.Stats(A));
        Assert.Single(store.Snapshot(B, 600));
        Assert.NotNull(store.Stats(B));
    }

    [Fact]
    public async Task Append_WhileReading_IsSafe()
    {
        var store = new RingBufferStore(250);
        var writer = Task.Run(() =>
        {
            for (var i = 0; i < 20000; i++)
            {
                store.Append(Batch(i, i));
            }
        }, TestContext.Current.CancellationToken);
        while (!writer.IsCompleted)
        {
            var points = store.Snapshot(A, 600);
            for (var i = 1; i < points.Count; i++)
            {
                Assert.True(points[i].UtcAt > points[i - 1].UtcAt);
            }
            _ = store.Stats(A);
        }
        await writer;
        Assert.Equal(2400, store.Snapshot(A, 600).Count);
    }
}
