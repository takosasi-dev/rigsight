// 9.16 の記録のファイル: 目印・電力量・構成の変化・ストレージの推移(FR-67・69・70・93、AC-70・AC-72・AC-75・AC-92)。
using System.Text.Json;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Records;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Records;

public sealed class RecordsTests : IDisposable
{
    private static readonly Serilog.ILogger Log = Serilog.Core.Logger.None;
    private readonly TempDir _dir = new();
    private readonly AppPaths _paths;
    private readonly FakeClock _clock = new();

    public RecordsTests() => _paths = new AppPaths(_dir.Path);

    public void Dispose() => _dir.Dispose();

    private static DateTime LocalToUtc(int y, int mo, int d, int h, int mi = 0, int s = 0) =>
        new DateTime(y, mo, d, h, mi, s, DateTimeKind.Local).ToUniversalTime();

    // ---- 壊れたファイル(AC-75) ----

    public static TheoryData<string> RecordFiles => ["markers", "energy", "snapshot", "config-changes", "storage-history"];

    [Theory]
    [MemberData(nameof(RecordFiles))]
    public void Load_BrokenFile_RenamedAndStartsEmpty(string name)
    {
        var path = Path.Combine(_dir.Path, name + ".json");
        File.WriteAllText(path, "{");

        IReadOnlyList<string> renamed = name switch
        {
            "markers" => new MarkerStore(_paths, _clock, Log) is var m && m.All.Count == 0 ? m.RenamedBrokenFiles : throw new InvalidOperationException(),
            "energy" => new EnergyMeter(_paths, _clock, Log) is var e && e.ThisMonth().TotalKwh == 0 ? e.RenamedBrokenFiles : throw new InvalidOperationException(),
            "storage-history" => new StorageHistory(_paths, _clock, Log) is var h && h.Entries("x").Count == 0 ? h.RenamedBrokenFiles : throw new InvalidOperationException(),
            _ => new ConfigChangeDetector(_paths, _clock, Log) is var c && c.History.Count == 0 ? c.RenamedBrokenFiles : throw new InvalidOperationException(),
        };

        var broken = Assert.Single(Directory.GetFiles(_dir.Path, $"{name}.broken-*.json"));
        Assert.Equal([broken], renamed);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("markers")]
    [InlineData("energy")]
    [InlineData("storage-history")]
    [InlineData("config-changes")]
    public void Load_ObjectOrNullElementInsteadOfList_Renamed(string name)
    {
        foreach (var content in new[] { "{}", "[null]" })
        {
            File.WriteAllText(Path.Combine(_dir.Path, name + ".json"), content);
            _ = name switch
            {
                "markers" => new MarkerStore(_paths, _clock, Log).RenamedBrokenFiles,
                "energy" => new EnergyMeter(_paths, _clock, Log).RenamedBrokenFiles,
                "storage-history" => new StorageHistory(_paths, _clock, Log).RenamedBrokenFiles,
                _ => new ConfigChangeDetector(_paths, _clock, Log).RenamedBrokenFiles,
            };
            Assert.NotEmpty(Directory.GetFiles(_dir.Path, $"{name}.broken-*.json"));
            foreach (var f in Directory.GetFiles(_dir.Path, $"{name}.broken-*.json"))
            {
                File.Delete(f);
            }
        }
    }

    [Fact]
    public void Load_FileMissing_NotRenamed()
    {
        Assert.Empty(new MarkerStore(_paths, _clock, Log).RenamedBrokenFiles);
        Assert.Empty(new EnergyMeter(_paths, _clock, Log).RenamedBrokenFiles);
        Assert.Empty(new ConfigChangeDetector(_paths, _clock, Log).RenamedBrokenFiles);
        Assert.Empty(new StorageHistory(_paths, _clock, Log).RenamedBrokenFiles);
    }

    // ---- 目印(FR-67) ----

    [Fact]
    public void Markers_AddRenameRemove_PersistAcrossReload()
    {
        var store = new MarkerStore(_paths, _clock, Log);
        var later = store.Add(_clock.UtcNow.AddMinutes(5), "後");
        var first = store.Add(_clock.UtcNow, MarkerStore.DefaultLabel);
        store.Rename(first.Id, "前");
        var gone = store.Add(_clock.UtcNow.AddMinutes(1), "消す");
        Assert.True(store.Remove(gone.Id));

        var reloaded = new MarkerStore(_paths, _clock, Log).All;
        Assert.Equal(["前", "後"], reloaded.Select(m => m.Label));
        Assert.Equal(DateTimeKind.Utc, reloaded[0].AtUtc.Kind);
        Assert.Equal(later.AtUtc, reloaded[1].AtUtc);
        Assert.False(store.Remove(Guid.NewGuid()));
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.tmp"));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    [InlineData(0, false)]
    public void Markers_LabelLength_1To30(int length, bool ok)
    {
        var store = new MarkerStore(_paths, _clock, Log);
        Assert.Equal(ok, MarkerStore.IsValidLabel(new string('目', length)));
        if (ok)
        {
            store.Add(_clock.UtcNow, new string('目', length));
        }
        else
        {
            Assert.Throws<ArgumentException>(() => store.Add(_clock.UtcNow, new string('目', length)));
        }
    }

    [Fact]
    public void Markers_Over2000_OldestRemoved()
    {
        var t0 = _clock.UtcNow;
        var existing = Enumerable.Range(0, MarkerStore.MaxMarkers).Select(i => new Marker(Guid.NewGuid(), t0.AddMinutes(i), $"m{i}")).ToList();
        JsonFile.SaveAtomic(_paths.MarkersFile, existing);
        var store = new MarkerStore(_paths, _clock, Log);

        store.Add(t0.AddMinutes(MarkerStore.MaxMarkers), "new");

        var all = new MarkerStore(_paths, _clock, Log).All;
        Assert.Equal(MarkerStore.MaxMarkers, all.Count);
        Assert.Equal("m1", all[0].Label);
        Assert.Equal("new", all[^1].Label);
    }

    // ---- 電力量(FR-69・E-37、AC-70) ----

    private static SampleBatch Batch(DateTime utc, double? cpu, double? gpu = null) =>
        new(utc, new Dictionary<SensorKey, double?> { [Cpu] = cpu, [Gpu] = gpu });

    private static readonly SensorKey Cpu = new("/intelcpu/0/power/0");
    private static readonly SensorKey Gpu = new("/gpu-nvidia/0/power/0");

    private static void Feed(EnergyMeter meter, DateTime startUtc, int seconds, Func<int, double?> cpu, Func<int, double?>? gpu = null)
    {
        for (var i = 0; i <= seconds; i++)
        {
            meter.OnSample(Batch(startUtc.AddSeconds(i), cpu(i), gpu?.Invoke(i)), Cpu, Gpu);
        }
    }

    [Fact]
    public void Energy_100WForOneHour_Is100Wh()
    {
        var start = LocalToUtc(2026, 10, 27, 10);
        _clock.UtcNow = start;
        var meter = new EnergyMeter(_paths, _clock, Log);

        Feed(meter, start, 3600, _ => 100, _ => 50);

        var today = meter.Today();
        Assert.Equal(0.1, today.CpuKwh, 9);
        Assert.Equal(0.05, today.GpuKwh, 9);
        Assert.Equal(0.15, today.TotalKwh, 9);
    }

    [Fact]
    public void Energy_AcrossLocalMidnight_SplitIntoDays()
    {
        var start = LocalToUtc(2026, 10, 27, 23, 30);
        _clock.UtcNow = start;
        var meter = new EnergyMeter(_paths, _clock, Log);

        Feed(meter, start, 3600, _ => 100);

        // 0:00:00 の取得(23:59:59 からの1秒)は取得の時刻の日に入る(E-37)
        Assert.Equal(100.0 * 1799 / 3600 / 1000, meter.ForDate(new DateOnly(2026, 10, 27)).CpuKwh, 9);
        Assert.Equal(100.0 * 1801 / 3600 / 1000, meter.ForDate(new DateOnly(2026, 10, 28)).CpuKwh, 9);
    }

    [Fact]
    public void Energy_NullValues_NotAdded()
    {
        var start = LocalToUtc(2026, 10, 27, 10);
        _clock.UtcNow = start;
        var meter = new EnergyMeter(_paths, _clock, Log);

        Feed(meter, start, 3600, i => i <= 1800 ? null : 100, _ => null);

        Assert.Equal(0.05, meter.Today().CpuKwh, 9);
        Assert.Equal(0, meter.Today().GpuKwh);
    }

    [Fact]
    public void Energy_NoPowerKey_NotAdded()
    {
        var start = LocalToUtc(2026, 10, 27, 10);
        _clock.UtcNow = start;
        var meter = new EnergyMeter(_paths, _clock, Log);

        meter.OnSample(Batch(start, 100), null, null);
        meter.OnSample(Batch(start.AddSeconds(1), 100), null, null);

        Assert.Equal(0, meter.Today().TotalKwh);
    }

    [Theory]
    [InlineData(3000, true)]
    [InlineData(3001, false)]
    [InlineData(-1000, false)]
    public void Energy_GapOver3Intervals_NotAdded(int gapMs, bool added)
    {
        var start = LocalToUtc(2026, 10, 27, 10);
        _clock.UtcNow = start;
        var meter = new EnergyMeter(_paths, _clock, Log) { IntervalMs = 1000 };

        meter.OnSample(Batch(start, 3600), Cpu, Gpu);
        meter.OnSample(Batch(start.AddMilliseconds(gapMs), 3600), Cpu, Gpu);

        Assert.Equal(added ? gapMs / 1000.0 / 1000 : 0, meter.Today().CpuKwh, 9);
    }

    [Fact]
    public void Energy_ThisMonth_SumsOnlyCurrentMonth()
    {
        JsonFile.SaveAtomic(_paths.EnergyFile, new List<EnergyDay>
        {
            new(new DateOnly(2026, 9, 30), 1000, 1000),
            new(new DateOnly(2026, 10, 1), 1000, 500),
            new(new DateOnly(2026, 10, 27), 2000, 0),
        });
        _clock.UtcNow = LocalToUtc(2026, 10, 27, 12);

        var meter = new EnergyMeter(_paths, _clock, Log);

        Assert.Equal(new EnergyTotals(3, 0.5), meter.ThisMonth());
        Assert.Equal(new EnergyTotals(2, 0), meter.Today());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(30.0, 3.0)]
    public void Energy_Cost_OnlyWithPrice(double? price, double? expected)
    {
        var cost = EnergyMeter.Cost(0.1, price);
        Assert.Equal(expected is null, cost is null);
        if (expected is { } e)
        {
            Assert.Equal(e, cost!.Value, 9);
        }
    }

    [Fact]
    public void Energy_SaveEvery60Seconds_AndFlush()
    {
        var start = LocalToUtc(2026, 10, 27, 10);
        _clock.UtcNow = start;
        var meter = new EnergyMeter(_paths, _clock, Log);

        for (var i = 0; i <= 59; i++)
        {
            _clock.UtcNow = start.AddSeconds(i);
            meter.OnSample(Batch(_clock.UtcNow, 100), Cpu, Gpu);
        }
        Assert.False(File.Exists(_paths.EnergyFile));

        _clock.UtcNow = start.AddSeconds(60);
        meter.OnSample(Batch(_clock.UtcNow, 100), Cpu, Gpu);
        Assert.True(File.Exists(_paths.EnergyFile));

        _clock.UtcNow = start.AddSeconds(61);
        meter.OnSample(Batch(_clock.UtcNow, 100), Cpu, Gpu);
        meter.Flush();
        var reloaded = new EnergyMeter(_paths, _clock, Log);
        Assert.Equal(100.0 * 61 / 3600 / 1000, reloaded.Today().CpuKwh, 9);
    }

    [Fact]
    public void Energy_Over400Days_OldestRemoved()
    {
        var first = new DateOnly(2025, 1, 1);
        JsonFile.SaveAtomic(_paths.EnergyFile, Enumerable.Range(0, 401).Select(i => new EnergyDay(first.AddDays(i), 1, 1)).ToList());
        var meter = new EnergyMeter(_paths, _clock, Log);

        meter.Flush();

        var days = JsonSerializer.Deserialize<List<EnergyDay>>(File.ReadAllText(_paths.EnergyFile), JsonFile.Options)!;
        Assert.Equal(EnergyMeter.MaxDays, days.Count);
        Assert.Equal(first.AddDays(1), days[0].Date);
    }

    [Fact]
    public async Task Energy_ConcurrentSamplesAndReads_DoNotThrow()
    {
        var start = LocalToUtc(2026, 10, 27, 10);
        _clock.UtcNow = start;
        var meter = new EnergyMeter(_paths, _clock, Log);

        var writer = Task.Run(() => Feed(meter, start, 2000, _ => 100), TestContext.Current.CancellationToken);
        while (!writer.IsCompleted)
        {
            _ = meter.Today();
            _ = meter.ThisMonth();
        }
        await writer;
        Assert.Equal(100.0 * 2000 / 3600 / 1000, meter.Today().CpuKwh, 9);
    }

    // ---- 構成の変化(FR-70・E-38、AC-72) ----

    private static StaticInfo Info(string driver = "32.0.15.6094", IReadOnlyDictionary<string, string>? errors = null, BoardSpec? board = null) => new(
        [new CpuSpec("Example CPU 8-Core", 8, 16, 2500, 4096, 16384)],
        [new GpuSpec("Example GPU 8GB", driver, null)],
        board ?? new BoardSpec("ASUSTeK", "PRIME B560-PLUS", "Rev 1.xx"),
        new BiosSpec("1601", null),
        [new MemoryModuleSpec("DIMM_A2", "BANK 1", 17179869184, 3200, 3200, "Kingston", "KF3200C16D4"),
         new MemoryModuleSpec("DIMM_B2", "BANK 3", 17179869184, 3200, 3200, "Kingston", "KF3200C16D4")],
        [new DiskSpec("WD_BLACK SN770 1TB", 1000204886016, 17, "731100WD", 4)],
        new OsSpec("Microsoft Windows 11 Home", "10.0.26200", "26200"),
        errors ?? new Dictionary<string, string>());

    [Fact]
    public void Config_FirstRun_RecordsOnlyWithoutChanges()
    {
        var changes = new ConfigChangeDetector(_paths, _clock, Log).Detect(Info());

        Assert.Empty(changes);
        Assert.True(File.Exists(_paths.SnapshotFile));
        Assert.False(File.Exists(_paths.ConfigChangesFile));
        var snapshot = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_paths.SnapshotFile))!;
        Assert.Equal("32 GB", snapshot["メモリの合計の容量"]);
        Assert.Equal("2", snapshot["メモリの枚数"]);
        Assert.Equal("Example GPU 8GB: 32.0.15.6094", snapshot["GPU のドライバの版"]);
    }

    [Fact]
    public void Config_SnapshotDriverRewritten_OneChangeRecorded()
    {
        new ConfigChangeDetector(_paths, _clock, Log).Detect(Info());
        var snapshot = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_paths.SnapshotFile))!;
        snapshot["GPU のドライバの版"] = "Example GPU 8GB: 31.0.15.1000";
        JsonFile.SaveAtomic(_paths.SnapshotFile, snapshot);

        var detector = new ConfigChangeDetector(_paths, _clock, Log);
        var change = Assert.Single(detector.Detect(Info()));

        Assert.Equal("GPU のドライバの版", change.Item);
        Assert.Equal("Example GPU 8GB: 31.0.15.1000", change.Before);
        Assert.Equal("Example GPU 8GB: 32.0.15.6094", change.After);
        Assert.Equal(_clock.UtcNow, change.AtUtc);
        Assert.Single(new ConfigChangeDetector(_paths, _clock, Log).History);
    }

    [Fact]
    public void Config_SameInfo_NoChange()
    {
        new ConfigChangeDetector(_paths, _clock, Log).Detect(Info());
        Assert.Empty(new ConfigChangeDetector(_paths, _clock, Log).Detect(Info()));
    }

    [Fact]
    public void Config_SectionNotObtainedThisTime_NoChangeAndPreviousKept()
    {
        new ConfigChangeDetector(_paths, _clock, Log).Detect(Info());

        var changes = new ConfigChangeDetector(_paths, _clock, Log).Detect(
            Info(driver: "99.0", errors: new Dictionary<string, string> { ["Gpu"] = "ManagementException: 無効なクラス" }, board: new BoardSpec("ASUSTeK", null, null)));

        Assert.Empty(changes);
        var snapshot = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_paths.SnapshotFile))!;
        Assert.Equal("Example GPU 8GB: 32.0.15.6094", snapshot["GPU のドライバの版"]);
        Assert.Equal("PRIME B560-PLUS", snapshot["マザーボードの型番"]);
        // 次に取れたときは、残した前回の値と比べる
        Assert.Single(new ConfigChangeDetector(_paths, _clock, Log).Detect(Info(driver: "99.0")));
    }

    [Fact]
    public void Config_ListOrderChanged_NoChange()
    {
        var two = Info() with { Disks = [new DiskSpec("B", 1, 17, "1", 4), new DiskSpec("A", 1, 17, "1", 4)] };
        new ConfigChangeDetector(_paths, _clock, Log).Detect(two);

        var swapped = two with { Disks = [.. two.Disks.Reverse()] };
        Assert.Empty(new ConfigChangeDetector(_paths, _clock, Log).Detect(swapped));
    }

    [Fact]
    public void Config_Over200Changes_OldestRemoved()
    {
        var detector = new ConfigChangeDetector(_paths, _clock, Log);
        detector.Detect(Info(driver: "0"));
        for (var i = 1; i <= 201; i++)
        {
            detector.Detect(Info(driver: i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        var history = new ConfigChangeDetector(_paths, _clock, Log).History;
        Assert.Equal(ConfigChangeDetector.MaxChanges, history.Count);
        Assert.EndsWith(": 1", history[0].Before, StringComparison.Ordinal);
    }

    // ---- ストレージの推移(FR-93・D-32・E-49、AC-92) ----

    private static StorageReading Drive(string hw, double? written = 10, double? life = 95, double? used = null, string model = "WD_BLACK SN770 1TB") =>
        new(hw, model, written, life, used, 41);

    [Fact]
    public void Storage_SameDayTwice_SecondNotWritten()
    {
        _clock.UtcNow = LocalToUtc(2026, 10, 28, 0, 0, 5);
        var history = new StorageHistory(_paths, _clock, Log);
        Assert.Equal(1, history.Record([Drive("/nvme/0")]));

        var restarted = new StorageHistory(_paths, _clock, Log);
        Assert.Equal(0, restarted.Record([Drive("/nvme/0", written: 11)]));

        var entry = Assert.Single(new StorageHistory(_paths, _clock, Log).Entries(StorageHistory.DriveKey("/nvme/0", "WD_BLACK SN770 1TB")));
        Assert.Equal(10, entry.DataWrittenTb);
        Assert.Equal(new DateOnly(2026, 10, 28), entry.Date);
    }

    [Fact]
    public void Storage_TwoDrivesSameModel_SeparateRows()
    {
        var history = new StorageHistory(_paths, _clock, Log);

        Assert.Equal(2, history.Record([Drive("/nvme/0"), Drive("/nvme/1")]));
        Assert.Single(history.Entries(StorageHistory.DriveKey("/nvme/0", "WD_BLACK SN770 1TB")));
        Assert.Single(history.Entries(StorageHistory.DriveKey("/nvme/1", "WD_BLACK SN770 1TB")));
    }

    [Fact]
    public void Storage_RemainingLifePresent_PercentageUsedNotStored()
    {
        var history = new StorageHistory(_paths, _clock, Log);
        history.Record([Drive("/nvme/0", life: 95, used: 5), Drive("/hdd/1", life: null, used: 7)]);

        var nvme = history.Entries(StorageHistory.DriveKey("/nvme/0", "WD_BLACK SN770 1TB"))[0];
        var hdd = history.Entries(StorageHistory.DriveKey("/hdd/1", "WD_BLACK SN770 1TB"))[0];
        Assert.Equal((95.0, (double?)null), (nvme.RemainingLifePct!.Value, nvme.PercentageUsedPct));
        Assert.Equal(((double?)null, 7.0), (hdd.RemainingLifePct, hdd.PercentageUsedPct!.Value));
    }

    [Fact]
    public void Storage_WritesPerDay_30And90Days()
    {
        var key = StorageHistory.DriveKey("/nvme/0", "WD_BLACK SN770 1TB");
        var today = new DateOnly(2026, 10, 28);
        // 90 日前 1 TB、30 日前 7 TB、今日 10 TB
        JsonFile.SaveAtomic(_paths.StorageHistoryFile, new List<StorageHistoryEntry>
        {
            new(today.AddDays(-91), key, 0.5, 99, null, 40),
            new(today.AddDays(-90), key, 1, 99, null, 40),
            new(today.AddDays(-30), key, 7, 97, null, 40),
            new(today, key, 10, 96, null, 40),
        });
        _clock.UtcNow = LocalToUtc(2026, 10, 28, 12);
        var history = new StorageHistory(_paths, _clock, Log);

        Assert.Equal(0.1, history.WrittenTbPerDay(key, 30)!.Value, 9);
        Assert.Equal(0.1, history.WrittenTbPerDay(key, 90)!.Value, 9);
    }

    [Fact]
    public void Storage_WritesPerDay_OnePointIsNull()
    {
        var history = new StorageHistory(_paths, _clock, Log);
        history.Record([Drive("/nvme/0")]);

        Assert.Null(history.WrittenTbPerDay(StorageHistory.DriveKey("/nvme/0", "WD_BLACK SN770 1TB"), 30));
    }

    [Fact]
    public void Storage_NextDay_NewRowWritten()
    {
        _clock.UtcNow = LocalToUtc(2026, 10, 27, 23, 59, 59);
        var history = new StorageHistory(_paths, _clock, Log);
        history.Record([Drive("/nvme/0", written: 10)]);
        _clock.UtcNow = LocalToUtc(2026, 10, 28, 0, 0, 1);
        history.Record([Drive("/nvme/0", written: 10.2)]);

        var key = StorageHistory.DriveKey("/nvme/0", "WD_BLACK SN770 1TB");
        Assert.Equal(2, history.Entries(key).Count);
        Assert.Equal(0.2, history.WrittenTbPerDay(key, 30)!.Value, 9);
    }

    [Fact]
    public void Storage_Over3650Days_OldestDayRemoved()
    {
        var key = StorageHistory.DriveKey("/nvme/0", "WD_BLACK SN770 1TB");
        _clock.UtcNow = LocalToUtc(2026, 10, 28, 12);
        var today = new DateOnly(2026, 10, 28);
        JsonFile.SaveAtomic(_paths.StorageHistoryFile,
            Enumerable.Range(1, StorageHistory.MaxDays).Select(i => new StorageHistoryEntry(today.AddDays(-i), key, i, 90, null, 40)).Reverse().ToList());
        var history = new StorageHistory(_paths, _clock, Log);

        history.Record([Drive("/nvme/0", written: 0)]);

        var entries = new StorageHistory(_paths, _clock, Log).Entries(key);
        Assert.Equal(StorageHistory.MaxDays, entries.Count);
        Assert.Equal(today.AddDays(-(StorageHistory.MaxDays - 1)), entries[0].Date);
        Assert.Equal(today, entries[^1].Date);
    }
}
