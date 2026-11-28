// AlertHistory の試験: 発報から作る1件の中身、500 件の上限(ちょうど・1つ超え)、壊れたファイル、時刻の並び、消す。
using RigSight.Core.Alerts;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Records;
using RigSight.Core.Settings;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Records;

public sealed class AlertHistoryTests : IDisposable
{
    private static readonly Serilog.ILogger Log = Serilog.Core.Logger.None;
    private static readonly DateTime T0 = new(2026, 10, 27, 12, 0, 0, DateTimeKind.Utc);
    private readonly TempDir _dir = new();
    private readonly AppPaths _paths;
    private readonly FakeClock _clock = new();

    public AlertHistoryTests() => _paths = new AppPaths(_dir.Path);

    public void Dispose() => _dir.Dispose();

    private AlertHistory New() => new(_paths, _clock, Log);

    private static AlertFiring Firing(DateTime at, double value = 73.04, bool notify = true, SensorKind? kind = SensorKind.Temperature) =>
        new(Guid.NewGuid(), new SensorKey("/gpu-nvidia/0/temperature/0"), "GPU Core", value, notify, "", "")
        {
            AtUtc = at,
            Comparison = Comparison.GreaterOrEqual,
            Threshold = 72,
            Kind = kind,
        };

    [Fact]
    public void Add_Firing_KeepsFieldsAndSavesToFile()
    {
        var h = New();
        var f = Firing(T0, notify: false);
        var e = h.Add(f);

        Assert.Equal(new AlertHistoryEntry(T0, f.RuleId, "/gpu-nvidia/0/temperature/0", "GPU Core", 73.04, "73.0 °C",
            Comparison.GreaterOrEqual, 72, "72.0 °C", Notified: false), e);
        var back = Assert.Single(New().All);
        Assert.Equal(e, back);
        Assert.Equal(DateTimeKind.Utc, back.AtUtc.Kind);
    }

    [Fact]
    public void Add_UnknownKind_OneDecimalNoUnit()
    {
        var e = New().Add(Firing(T0, value: 3.14159, kind: null));
        Assert.Equal(("3.1", "72.0"), (e.ValueText, e.ThresholdText));
    }

    [Theory]
    [InlineData(500, 500)]
    [InlineData(501, 500)]
    public void Add_OverLimit_DropsOldest(int added, int kept)
    {
        var h = New();
        for (var i = 0; i < added; i++)
        {
            h.Add(Firing(T0.AddSeconds(i)));
        }
        var all = New().All;
        Assert.Equal(kept, all.Count);
        Assert.Equal(T0.AddSeconds(added - kept), all[0].AtUtc);
        Assert.Equal(T0.AddSeconds(added - 1), all[^1].AtUtc);
    }

    [Fact]
    public void Add_OutOfOrder_KeepsTimeOrder()
    {
        var h = New();
        h.Add(Firing(T0.AddSeconds(10)));
        h.Add(Firing(T0));
        h.Add(Firing(T0.AddSeconds(5)));
        Assert.Equal([T0, T0.AddSeconds(5), T0.AddSeconds(10)], New().All.Select(e => e.AtUtc));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[{\"atUtc\":\"2026-10-27T12:00:00Z\"}]")]
    public void Load_BrokenFile_RenamedAndStartsEmpty(string content)
    {
        File.WriteAllText(_paths.AlertHistoryFile, content);
        var h = New();
        Assert.Empty(h.All);
        var broken = Assert.Single(Directory.GetFiles(_dir.Path, "alert-history.broken-*.json"));
        Assert.Equal([broken], h.RenamedBrokenFiles);
        Assert.False(File.Exists(_paths.AlertHistoryFile));
    }

    [Fact]
    public void Load_FileMissing_NotRenamed() => Assert.Empty(New().RenamedBrokenFiles);

    [Fact]
    public void Clear_EmptiesListButKeepsFile()
    {
        var h = New();
        h.Add(Firing(T0));
        h.Clear();
        Assert.Empty(h.All);
        Assert.True(File.Exists(_paths.AlertHistoryFile));
        Assert.Empty(New().All);
    }

    [Fact]
    public void AlertEngine_Fire_FillsTimeComparisonThresholdKind()
    {
        var pc = Sessions.Machine.Create(8, Sessions.Machine.GpuType.DesktopNvidia);
        var engine = new AlertEngine();
        engine.Configure([new AlertRule { Enabled = true, Sensor = RigSight.Core.Catalog.RoleIds.CpuTemperature, Comparison = Comparison.LessOrEqual, Threshold = 30, Clear = 35, SustainSeconds = 0 }], pc.Directory);
        pc.Values[pc.CpuTemperature] = 20;
        var f = Assert.Single(engine.Evaluate(pc.Batch(T0)));
        Assert.Equal((T0, Comparison.LessOrEqual, 30.0, (SensorKind?)SensorKind.Temperature), (f.AtUtc, f.Comparison, f.Threshold, f.Kind));
    }
}
