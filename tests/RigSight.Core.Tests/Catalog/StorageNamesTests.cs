// ストレージのセンサーの名前の候補の試験。実機(管理者)で見た名前: SATA は Temperature、NVMe は Composite Temperature、寿命は Life。
using RigSight.Core.Catalog;
using RigSight.Core.Model;

namespace RigSight.Core.Tests.Catalog;

public class StorageNamesTests
{
    private static SensorInfo Sensor(string hw, string id, SensorKind kind, string name) =>
        new(new SensorKey(id), DeviceKind.Storage, "Example SSD", hw, kind, name, 0);

    [Theory]
    [InlineData("Temperature", "Remaining Life")]
    [InlineData("Composite Temperature", "Life")]
    public void Drives_TemperatureAndLifeNames_AreFound(string temperatureName, string lifeName)
    {
        SensorInfo[] sensors =
        [
            Sensor("/nvme/0", "/nvme/0/temperature/9", SensorKind.Temperature, "Warning Temperature"),
            Sensor("/nvme/0", "/nvme/0/temperature/0", SensorKind.Temperature, temperatureName),
            Sensor("/nvme/0", "/nvme/0/level/0", SensorKind.Level, lifeName),
            Sensor("/nvme/0", "/nvme/0/load/0", SensorKind.Load, "Used Space"),
        ];
        var catalog = new SensorCatalog(sensors, new Dictionary<string, string>(), new Dictionary<string, string>());
        var values = new Dictionary<SensorKey, double?>
        {
            [new("/nvme/0/temperature/9")] = 81,
            [new("/nvme/0/temperature/0")] = 42,
            [new("/nvme/0/level/0")] = 99,
            [new("/nvme/0/load/0")] = 85,
        };

        var row = Assert.Single(catalog.Drives(values));

        Assert.Equal(42, row.TemperatureC);
        Assert.Equal(99, row.RemainingLifePct);
        Assert.Equal(85, row.UsedSpacePct);
    }

    [Fact]
    public void Synthesizer_NvmeCompositeTemperature_BecomesFirstDriveTemperature()
    {
        SensorInfo[] sensors =
        [
            Sensor("/nvme/0", "/nvme/0/temperature/9", SensorKind.Temperature, "Warning Temperature"),
            Sensor("/nvme/0", "/nvme/0/temperature/0", SensorKind.Temperature, "Composite Temperature"),
        ];
        var synth = new Synthesizer(sensors);
        var values = new Dictionary<SensorKey, double?>
        {
            [new("/nvme/0/temperature/9")] = 81,
            [new("/nvme/0/temperature/0")] = 42,
        };

        synth.AddTo(values);

        Assert.Equal(42, values[RoleIds.SyntheticKey(RoleIds.StorageFirstTemperature)]);
    }
}
