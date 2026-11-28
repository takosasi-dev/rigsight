// 代表センサーの役割の表(仕様書 9.4)。候補名は仕様書の初期案のままで、実物に無い名前は足していない。
// 自動選択の規則そのものは SensorCatalog が受け持つ。
using RigSight.Core.Model;

namespace RigSight.Core.Catalog;

/// <param name="Candidates">自動選択の候補名(上から順に LhmName と完全一致で探す)。空なら自動選択しない。</param>
/// <param name="Synthetic">元のセンサーから計算する派生値。</param>
/// <param name="IsList">一覧の値(カードでは1つと数えるが、ログ・アラート・オーバーレイには使えない)。</param>
public sealed record RoleDefinition(
    string Id, DeviceKind Device, SensorKind Kind, string Label,
    IReadOnlyList<string> Candidates, bool Synthetic = false, bool IsList = false);

/// <summary>ストレージのセンサーの名前(実機で確かめた物)。SATA は Temperature・NVMe は Composite Temperature、寿命は Life。</summary>
public static class StorageNames
{
    public static readonly string[] Temperature = ["Temperature", "Composite Temperature"];
    public static readonly string[] Life = ["Remaining Life", "Life"];

    /// <summary>候補の名前の順に探し、最初に当たったセンサー。</summary>
    public static SensorInfo? Find(IEnumerable<SensorInfo> sensors, string[] names, SensorKind? kind = null)
    {
        var list = sensors as IReadOnlyList<SensorInfo> ?? [.. sensors];
        foreach (var name in names)
        {
            if (list.FirstOrDefault(s => s.LhmName == name && (kind is null || s.Kind == kind)) is { } hit)
            {
                return hit;
            }
        }
        return null;
    }
}

public static class Roles
{
    public static IReadOnlyList<RoleDefinition> All { get; } =
    [
        new(RoleIds.CpuTemperature, DeviceKind.Cpu, SensorKind.Temperature, "CPU 温度", ["CPU Package", "Core (Tctl/Tdie)", "Core Max", "Core Average"]),
        new(RoleIds.CpuLoad, DeviceKind.Cpu, SensorKind.Load, "CPU 使用率", ["CPU Total"]),
        new(RoleIds.CpuPower, DeviceKind.Cpu, SensorKind.Power, "CPU 電力", ["CPU Package", "Package"]),
        new(RoleIds.CpuClock, DeviceKind.Cpu, SensorKind.Clock, "CPU クロック", [], Synthetic: true),
        new(RoleIds.CpuMaxCoreLoad, DeviceKind.Cpu, SensorKind.Load, "最も高いコアの使用率", [], Synthetic: true),
        new(RoleIds.GpuTemperature, DeviceKind.Gpu, SensorKind.Temperature, "GPU 温度", ["GPU Core"]),
        new(RoleIds.GpuHotSpot, DeviceKind.Gpu, SensorKind.Temperature, "GPU ホットスポット", ["GPU Hot Spot"]),
        new(RoleIds.GpuLoad, DeviceKind.Gpu, SensorKind.Load, "GPU 使用率", ["GPU Core"]),
        new(RoleIds.GpuPower, DeviceKind.Gpu, SensorKind.Power, "GPU 電力", ["GPU Package", "GPU Power"]),
        new(RoleIds.GpuVramUsed, DeviceKind.Gpu, SensorKind.SmallData, "VRAM 使用量", ["GPU Memory Used"]),
        new(RoleIds.GpuVramTotal, DeviceKind.Gpu, SensorKind.SmallData, "VRAM 総量", ["GPU Memory Total"]),
        new(RoleIds.MotherboardTemperature, DeviceKind.Motherboard, SensorKind.Temperature, "マザーボード温度", []),
        new(RoleIds.MotherboardFans, DeviceKind.Motherboard, SensorKind.Fan, "ファン", [], Synthetic: true, IsList: true),
        new(RoleIds.MemoryUsed, DeviceKind.Memory, SensorKind.Data, "メモリ使用量", ["Memory Used"]),
        new(RoleIds.MemoryLoad, DeviceKind.Memory, SensorKind.Load, "メモリ使用率", ["Memory"]),
        new(RoleIds.MemoryAvailable, DeviceKind.Memory, SensorKind.Data, "メモリ空き", ["Memory Available"]),
        new(RoleIds.StorageDrives, DeviceKind.Storage, SensorKind.Other, "ドライブの一覧", [], Synthetic: true, IsList: true),
        new(RoleIds.StorageFirstTemperature, DeviceKind.Storage, SensorKind.Temperature, "最初のドライブの温度", [], Synthetic: true),
        new(RoleIds.FpsCurrent, DeviceKind.Gpu, SensorKind.FrameRate, "FPS", [], Synthetic: true),
        new(RoleIds.FpsLow1, DeviceKind.Gpu, SensorKind.FrameRate, "FPS 下位 1%", [], Synthetic: true),
        new(RoleIds.FpsFrameTime, DeviceKind.Gpu, SensorKind.FrameTime, "フレーム時間", [], Synthetic: true),
    ];

    private static readonly Dictionary<string, RoleDefinition> ById = All.ToDictionary(r => r.Id, StringComparer.Ordinal);

    public static RoleDefinition? Find(string id) => ById.GetValueOrDefault(id);

    public static bool IsRoleId(string valueRef) => ById.ContainsKey(valueRef);

    /// <summary>FPS の役割(計測がオンで取得元がある時だけ一覧にある)。</summary>
    public static bool IsFps(string roleId) => roleId is RoleIds.FpsCurrent or RoleIds.FpsLow1 or RoleIds.FpsFrameTime;
}
