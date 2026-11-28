// 構成図の中身の組み立ての試験: 箱の親子、GPU とドライブの名前の照合、ファンの列、容量の書式、印の文字。
using RigSight.App.Pages.Topology;
using RigSight.Core.Alerts;
using RigSight.Core.Catalog;
using RigSight.Core.Model;

namespace RigSight.App.Tests.Topology;

public sealed class TopologyModelTests
{
    private static SensorInfo Sensor(DeviceKind device, string hardwareId, string hardwareName, string hardwareType, SensorKind kind, string name, int index) =>
        new(new SensorKey($"{hardwareId}/{kind.ToString().ToLowerInvariant()}/{index}"), device, hardwareName, hardwareId, kind, name, index) { HardwareType = hardwareType };

    private static SensorCatalog Catalog(params SensorInfo[] sensors) =>
        new(sensors, new Dictionary<string, string>(), new Dictionary<string, string>());

    private static StaticInfo Info(
        IReadOnlyList<GpuSpec>? gpus = null, IReadOnlyList<MemoryModuleSpec>? memory = null, IReadOnlyList<DiskSpec>? disks = null) =>
        new(
            [new CpuSpec("Example CPU 8-Core", 8, 16, 3600, 4096, 16384)],
            gpus ?? [],
            new BoardSpec("Example Inc.", "B000 GAMING", "1.0"),
            new BiosSpec("F12", null),
            memory ?? [],
            disks ?? [],
            null,
            new Dictionary<string, string>());

    [Fact]
    public void Build_頂点はマザーボードで_下に_CPU_GPU_メモリ_ストレージの順に並ぶ()
    {
        var root = TopologyModel.Build(Info(), Catalog());

        Assert.Equal("マザーボード", root.Title);
        Assert.Equal("Example Inc. B000 GAMING", root.Name);
        Assert.Equal("BIOS F12", root.Detail);
        Assert.Equal(["CPU", "GPU", "メモリ", "ストレージ"], root.Children.Select(c => c.Title));
        Assert.Equal("8 コア 16 スレッド", root.Children[0].Detail);
    }

    [Fact]
    public void Build_仕様が空_型番は取得できませんと出て落ちない()
    {
        var root = TopologyModel.Build(StaticInfo.Empty, Catalog());

        Assert.Equal(TopologyModel.Unknown, root.Name);
        Assert.Equal(TopologyModel.Unknown, root.Children[0].Name);
        Assert.Equal(TopologyModel.Unknown, root.Children.Single(c => c.Title == "メモリ").Name);
        Assert.Empty(root.Children.Single(c => c.Title == "ストレージ").Children);
    }

    [Fact]
    public void Build_GPU_センサーの取れる台が先で値を持ち_WMI_にだけ出る台は名前だけ()
    {
        var catalog = Catalog(
            Sensor(DeviceKind.Gpu, "/gpu-nvidia/0", "Example GPU 8GB", "GpuNvidia", SensorKind.Temperature, "GPU Core", 0),
            Sensor(DeviceKind.Gpu, "/gpu-nvidia/0", "Example GPU 8GB", "GpuNvidia", SensorKind.Load, "GPU Core", 0));
        var info = Info(gpus: [new GpuSpec("Example Old GPU", "1.0", null), new GpuSpec("example gpu 8gb", "32.0", null)]);

        var gpus = TopologyModel.Build(info, catalog).Children.Where(c => c.Title == "GPU").ToList();

        Assert.Equal(2, gpus.Count);
        Assert.Equal("Example GPU 8GB", gpus[0].Name);
        Assert.Equal("ドライバ 32.0", gpus[0].Detail);
        Assert.Equal(["温度", "使用率"], gpus[0].Values.Select(v => v.Label));
        Assert.Equal("/gpu-nvidia/0/temperature/0", gpus[0].Values[0].Ref);
        Assert.Equal("Example Old GPU", gpus[1].Name);
        Assert.Empty(gpus[1].Values);
    }

    [Fact]
    public void Build_メモリ_合計と枚数を出し_スロットごとの箱を子に持つ()
    {
        var info = Info(memory:
        [
            new MemoryModuleSpec("DIMM_A2", "BANK 1", 16L << 30, 3200, 3200, "Example", "EX-16G"),
            new MemoryModuleSpec("DIMM_B2", "BANK 3", 16L << 30, 3200, 2667, "Example", null),
        ]);

        var memory = TopologyModel.Build(info, Catalog()).Children.Single(c => c.Title == "メモリ");

        Assert.Equal("32 GB(2 枚)", memory.Name);
        Assert.Equal(["DIMM_A2", "DIMM_B2"], memory.Children.Select(c => c.Title));
        Assert.Equal("16 GB", memory.Children[0].Name);
        Assert.Equal("3200 MT/s・EX-16G", memory.Children[0].Detail);
        Assert.Equal("2667 MT/s", memory.Children[1].Detail);
    }

    [Fact]
    public void Build_ストレージ_名前の合う台の値を当て_センサーにだけ出る台は後ろに足す()
    {
        var catalog = Catalog(
            Sensor(DeviceKind.Storage, "/nvme/0", "Example SSD 1TB", "Storage", SensorKind.Temperature, "Temperature", 0),
            Sensor(DeviceKind.Storage, "/nvme/0", "Example SSD 1TB", "Storage", SensorKind.Load, "Used Space", 0),
            Sensor(DeviceKind.Storage, "/hdd/9", "Other Drive", "Storage", SensorKind.Temperature, "Temperature", 0));
        var info = Info(disks:
        [
            new DiskSpec("Example SSD 1TB", 1_000_204_886_016, 17, "FW1", 4),
            new DiskSpec("Example USB HDD", 4_000_787_030_016, 7, "FW2", 3),
        ]);

        var storage = TopologyModel.Build(info, catalog).Children.Single(c => c.Title == "ストレージ");

        Assert.Equal("3 台", storage.Name);
        Assert.Equal(["Example SSD 1TB", "Example USB HDD", "Other Drive"], storage.Children.Select(c => c.Name));
        Assert.Equal("932 GB・NVMe・SSD", storage.Children[0].Detail);
        Assert.Equal(["温度", "使用率"], storage.Children[0].Values.Select(v => v.Label));
        Assert.Equal("3.6 TB・USB・HDD", storage.Children[1].Detail);
        Assert.Empty(storage.Children[1].Values);
        Assert.Equal(["温度"], storage.Children[2].Values.Select(v => v.Label));
    }

    [Fact]
    public void Build_回っているファンがある_最後にファンの箱と1つずつの箱を足す()
    {
        var fans = new List<FanRow>
        {
            new(new SensorKey("/lpc/nct0000/fan/1"), "CPU ファン", 1555),
            new(new SensorKey("/lpc/nct0000/fan/2"), "Fan #2", 640),
        };

        var root = TopologyModel.Build(Info(), Catalog(), fans);

        var group = root.Children[^1];
        Assert.Equal(["CPU", "GPU", "メモリ", "ストレージ", "ファン"], root.Children.Select(c => c.Title));
        Assert.Equal("2 個", group.Name);
        Assert.Equal(DeviceKind.Motherboard, group.Device);
        Assert.Equal(["CPU ファン", "Fan #2"], group.Children.Select(c => c.Name));
        Assert.Equal("回転数", group.Children[0].Values.Single().Label);
        Assert.True(group.Children[0].Values.Single().HideLabel);
        Assert.Equal("/lpc/nct0000/fan/2", group.Children[1].Values.Single().Ref);
        Assert.Equal(SensorKind.Fan, group.Children[1].Values.Single().Kind);
        Assert.All(group.Children, c => Assert.Equal(DeviceKind.Motherboard, c.Device));
    }

    [Fact]
    public void Build_回っているファンが無い_ファンの箱を作らない()
    {
        Assert.DoesNotContain(TopologyModel.Build(Info(), Catalog(), []).Children, c => c.Title == "ファン");
        Assert.DoesNotContain(TopologyModel.Build(Info(), Catalog(), null).Children, c => c.Title == "ファン");
    }

    [Fact]
    public void FanStamp_鍵の組だけで決まる_回転数や名前が変わっても同じ()
    {
        var a = new List<FanRow> { new(new SensorKey("/lpc/nct0000/fan/1"), "CPU ファン", 1555) };
        var b = new List<FanRow> { new(new SensorKey("/lpc/nct0000/fan/1"), "別の名前", 900) };
        var c = new List<FanRow> { new(new SensorKey("/lpc/nct0000/fan/1"), "CPU ファン", 1555), new(new SensorKey("/lpc/nct0000/fan/2"), "Fan #2", 640) };

        Assert.Equal(TopologyModel.FanStamp(a), TopologyModel.FanStamp(b));
        Assert.NotEqual(TopologyModel.FanStamp(a), TopologyModel.FanStamp(c));
        Assert.Equal("", TopologyModel.FanStamp([]));
    }

    [Theory]
    [InlineData(AlertLevel.None, null)]
    [InlineData(AlertLevel.Amber, "注意")]
    [InlineData(AlertLevel.Red, "警告")]
    public void BadgeText_基準を超えたときだけ文字の印(AlertLevel level, string? expected) =>
        Assert.Equal(expected, TopologyModel.BadgeText(level));

    [Theory]
    [InlineData(null, "取得できません")]
    [InlineData(0L, "取得できません")]
    [InlineData(17179869184L, "16 GB")]
    [InlineData(8589934592L + 536870912L, "8.5 GB")]
    [InlineData(1_000_204_886_016L, "932 GB")]
    [InlineData(1073741824L * 1000, "1.0 TB")]
    [InlineData(4_000_787_030_016L, "3.6 TB")]
    public void Capacity_1024_進で_GB_か_TB_にする(long? bytes, string expected) =>
        Assert.Equal(expected, TopologyModel.Capacity(bytes));
}
