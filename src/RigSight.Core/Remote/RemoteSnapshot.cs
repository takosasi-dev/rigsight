// 同じ LAN から見る画面に渡す、今の値の写し(JSON)。役割(RoleIds)とセンサーの一覧から引き、値なしは null、単位は別の欄。
// 返すのはセンサーの値と、機種名(CPU・GPU・ドライブ)とファンの表示名まで。センサーの鍵・PC の名前・利用者の名前は入れない。
// 数は表示の桁に丸め、JSON は System.Text.Json で作る。
using System.Text.Json.Nodes;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Model;

namespace RigSight.Core.Remote;

public static class RemoteSnapshot
{
    /// <param name="catalog">今のセンサーの一覧。</param>
    /// <param name="batch">最新の取得(まだ無ければ null で、値は全部 null)。</param>
    public static string ToJson(SensorCatalog catalog, SampleBatch? batch)
    {
        var values = batch?.Values ?? new Dictionary<SensorKey, double?>();
        JsonObject Role(string roleId) =>
            catalog.Resolve(roleId) is { } key && catalog.Find(key) is { } info
                ? Value(values.GetValueOrDefault(key), info.Kind)
                : new JsonObject { ["value"] = null, ["unit"] = "" };
        string? UnitName(DeviceKind device, string? hardwareId = null) =>
            catalog.Units(device).FirstOrDefault(u => hardwareId is null || u.HardwareIdentifier == hardwareId)?.Name;

        var root = new JsonObject
        {
            ["time"] = batch?.UtcAt.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
            ["cpu"] = new JsonObject
            {
                ["name"] = UnitName(DeviceKind.Cpu),
                ["temperature"] = Role(RoleIds.CpuTemperature),
                ["load"] = Role(RoleIds.CpuLoad),
                ["power"] = Role(RoleIds.CpuPower),
                ["clock"] = Role(RoleIds.CpuClock),
            },
            ["gpu"] = new JsonObject
            {
                ["name"] = catalog.PrimaryGpuHardwareId is { } gpu ? UnitName(DeviceKind.Gpu, gpu) : null,
                ["temperature"] = Role(RoleIds.GpuTemperature),
                ["load"] = Role(RoleIds.GpuLoad),
                ["power"] = Role(RoleIds.GpuPower),
                ["vramUsed"] = Role(RoleIds.GpuVramUsed),
                ["vramTotal"] = Role(RoleIds.GpuVramTotal),
            },
            ["memory"] = new JsonObject
            {
                ["used"] = Role(RoleIds.MemoryUsed),
                ["available"] = Role(RoleIds.MemoryAvailable),
                ["load"] = Role(RoleIds.MemoryLoad),
            },
            ["drives"] = new JsonArray([.. catalog.Drives(values).Select(d => (JsonNode)new JsonObject
            {
                ["name"] = d.Name,
                ["temperature"] = Value(d.TemperatureC, SensorKind.Temperature),
                ["usedSpace"] = Value(d.UsedSpacePct, SensorKind.Load),
                ["life"] = Value(d.RemainingLifePct, SensorKind.Load),
            })]),
            ["fans"] = new JsonArray([.. catalog.Fans(values).Select(f => (JsonNode)new JsonObject
            {
                ["name"] = f.Name,
                ["rpm"] = Value(f.Rpm, SensorKind.Fan),
            })]),
            // FPS の計測がオフ・取得元が無い時は、センサーが一覧に無いので null
            ["fps"] = catalog.Resolve(RoleIds.FpsCurrent) is null ? null : new JsonObject
            {
                ["current"] = Role(RoleIds.FpsCurrent),
                ["low1"] = Role(RoleIds.FpsLow1),
                ["frameTime"] = Role(RoleIds.FpsFrameTime),
            },
        };
        return root.ToJsonString();
    }

    /// <summary>{ value: 表示の桁に丸めた数か null, unit: 単位 }。NaN・無限大は null。</summary>
    private static JsonObject Value(double? value, SensorKind kind) => new()
    {
        ["value"] = value is { } v && double.IsFinite(v) ? Math.Round(v, ValueFormat.Decimals(kind), MidpointRounding.AwayFromZero) : null,
        ["unit"] = ValueFormat.Unit(kind),
    };
}
