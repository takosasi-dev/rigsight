// 構成図の中身(どの箱を、どの親の下に、何を出すか)を、仕様(WMI)とセンサーの一覧から組み立てる。
// 画面の部品は持たない。PC を特定できる値は扱わない(型番・容量・位置だけ)。
using System.Globalization;
using RigSight.App.Pages.Detail;
using RigSight.Core.Alerts;
using RigSight.Core.Catalog;
using RigSight.Core.Model;

namespace RigSight.App.Pages.Topology;

/// <param name="Ref">値の参照(役割の ID かセンサーの鍵)。</param>
/// <param name="HideLabel">画面ではラベルを出さない(読み上げには使う)。幅の狭いファンの箱で、値を切らないため。</param>
internal sealed record TopoValue(string Label, string Ref, SensorKind Kind, bool HideLabel = false);

/// <param name="Title">箱の種類(「CPU」「スロット」など)。</param>
/// <param name="Name">型番。取れなければ「取得できません」。</param>
/// <param name="Detail">仕様の1行(コア数・容量・接続など)。無ければ空。</param>
/// <param name="Device">押したときに開く詳細ページの区分。</param>
internal sealed record TopoNode(
    string Id, string Title, string Name, string Detail, DeviceKind Device,
    IReadOnlyList<TopoValue> Values, IReadOnlyList<TopoNode> Children);

internal static class TopologyModel
{
    public const string Unknown = "取得できません";

    /// <summary>頂点(マザーボード)と、その下の箱(CPU・GPU・メモリ・ストレージ、回っているファンがあればファン)を作る。</summary>
    /// <param name="fans">今回っているマザーボードのファン(Catalog.Fans)。null か空ならファンの箱を作らない。</param>
    public static TopoNode Build(StaticInfo info, SensorCatalog catalog, IReadOnlyList<FanRow>? fans = null)
    {
        var groups = new List<TopoNode> { Cpu(info, catalog) };
        groups.AddRange(Gpus(info, catalog));
        groups.Add(Memory(info));
        groups.Add(Storage(info, catalog));
        if (fans is { Count: > 0 })
        {
            groups.Add(Fans(fans));
        }

        var board = info.Board;
        var name = board is null ? Unknown : Join(" ", board.Manufacturer, board.Product);
        var detail = info.Bios?.Version is { Length: > 0 } bios ? "BIOS " + bios : "";
        return new TopoNode("Board", "マザーボード", name.Length > 0 ? name : Unknown, detail, DeviceKind.Motherboard,
            [new TopoValue("温度", RoleIds.MotherboardTemperature, SensorKind.Temperature)], groups);
    }

    private static TopoNode Cpu(StaticInfo info, SensorCatalog catalog)
    {
        var cpu = info.Cpus.FirstOrDefault();
        var name = cpu?.Name ?? catalog.Units(DeviceKind.Cpu).FirstOrDefault()?.Name ?? Unknown;
        var detail = cpu is { Cores: { } cores, Threads: { } threads } ? $"{cores} コア {threads} スレッド" : "";
        return new TopoNode("Cpu", "CPU", name, detail, DeviceKind.Cpu,
        [
            new TopoValue("温度", RoleIds.CpuTemperature, SensorKind.Temperature),
            new TopoValue("使用率", RoleIds.CpuLoad, SensorKind.Load),
        ], []);
    }

    /// <summary>センサーの取れる GPU を先に(主の GPU が最初)、WMI にだけ出る GPU を後に並べる。</summary>
    private static List<TopoNode> Gpus(StaticInfo info, SensorCatalog catalog)
    {
        var nodes = new List<TopoNode>();
        var units = catalog.Units(DeviceKind.Gpu)
            .OrderByDescending(u => u.HardwareIdentifier == catalog.PrimaryGpuHardwareId)
            .ToList();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var unit in units)
        {
            used.Add(unit.Name.Trim());
            var values = new List<TopoValue>();
            if (Sensor(catalog, unit.HardwareIdentifier, "GPU Core", SensorKind.Temperature) is { } temp)
            {
                values.Add(new TopoValue("温度", temp.Key.Identifier, SensorKind.Temperature));
            }
            if (Sensor(catalog, unit.HardwareIdentifier, "GPU Core", SensorKind.Load) is { } load)
            {
                values.Add(new TopoValue("使用率", load.Key.Identifier, SensorKind.Load));
            }
            var driver = info.Gpus.FirstOrDefault(g => SameName(g.Name, unit.Name))?.DriverVersion;
            nodes.Add(new TopoNode("Gpu" + nodes.Count, "GPU", unit.Name, driver is null ? "" : "ドライバ " + driver, DeviceKind.Gpu, values, []));
        }
        foreach (var gpu in info.Gpus.Where(g => g.Name is { Length: > 0 } n && !used.Contains(n.Trim())))
        {
            nodes.Add(new TopoNode("Gpu" + nodes.Count, "GPU", gpu.Name!, gpu.DriverVersion is null ? "" : "ドライバ " + gpu.DriverVersion, DeviceKind.Gpu, [], []));
        }
        if (nodes.Count == 0)
        {
            nodes.Add(new TopoNode("Gpu0", "GPU", Unknown, "", DeviceKind.Gpu, [], []));
        }
        return nodes;
    }

    private static TopoNode Memory(StaticInfo info)
    {
        var total = info.Memory.Sum(m => m.CapacityBytes ?? 0);
        var name = info.Memory.Count == 0 ? Unknown : $"{Capacity(total)}({info.Memory.Count} 枚)";
        var slots = info.Memory.Select((m, i) => new TopoNode(
            "Dimm" + i, m.DeviceLocator ?? "スロット", Capacity(m.CapacityBytes),
            Join("・", m.ConfiguredSpeedMts is { } s ? s.ToString(CultureInfo.InvariantCulture) + " MT/s" : null, m.PartNumber),
            DeviceKind.Memory, [], [])).ToList();
        return new TopoNode("Memory", "メモリ", name, "", DeviceKind.Memory,
        [
            new TopoValue("使用率", RoleIds.MemoryLoad, SensorKind.Load),
            new TopoValue("使用量", RoleIds.MemoryUsed, SensorKind.Data),
        ], slots);
    }

    /// <summary>WMI のドライブに、名前の合うセンサーの台を当てる。センサーにだけ出る台は後ろに足す。</summary>
    private static TopoNode Storage(StaticInfo info, SensorCatalog catalog)
    {
        var units = catalog.Units(DeviceKind.Storage).ToList();
        var drives = new List<TopoNode>();
        foreach (var disk in info.Disks)
        {
            var unit = units.FirstOrDefault(u => SameName(u.Name, disk.FriendlyName));
            if (unit is not null)
            {
                units.Remove(unit);
            }
            var detail = Join("・", disk.SizeBytes is null ? null : Capacity(disk.SizeBytes),
                disk.BusType is { } bus ? SpecText.BusType(bus) : null,
                disk.MediaType is { } media ? SpecText.MediaType(media) : null);
            drives.Add(new TopoNode("Drive" + drives.Count, "ドライブ", disk.FriendlyName ?? unit?.Name ?? Unknown, detail,
                DeviceKind.Storage, DriveValues(catalog, unit?.HardwareIdentifier), []));
        }
        foreach (var unit in units)
        {
            drives.Add(new TopoNode("Drive" + drives.Count, "ドライブ", unit.Name, "", DeviceKind.Storage, DriveValues(catalog, unit.HardwareIdentifier), []));
        }
        var name = drives.Count == 0 ? Unknown : $"{drives.Count} 台";
        return new TopoNode("Storage", "ストレージ", name, "", DeviceKind.Storage, [], drives);
    }

    /// <summary>ファンの箱(n 個)と、1つずつの箱(表示名と回転数)。押すとマザーボードの詳細。</summary>
    private static TopoNode Fans(IReadOnlyList<FanRow> fans)
    {
        var leaves = fans.Select((f, i) => new TopoNode("Fan" + i, "ファン", f.Name, "", DeviceKind.Motherboard,
            [new TopoValue("回転数", f.Key.Identifier, SensorKind.Fan, HideLabel: true)], [])).ToList();
        return new TopoNode("Fans", "ファン", $"{fans.Count} 個", "", DeviceKind.Motherboard, [], leaves);
    }

    /// <summary>箱の印の文字(色だけで区別しない。画面設計書 3.5)。アラートの基準を超えていなければ null。</summary>
    public static string? BadgeText(AlertLevel level) => level switch
    {
        AlertLevel.Red => "警告",
        AlertLevel.Amber => "注意",
        _ => null,
    };

    /// <summary>ファンの箱を作り直す目安(回っているファンの鍵の集合。順は一覧の順)。</summary>
    public static string FanStamp(IReadOnlyList<FanRow> fans) => string.Join('|', fans.Select(f => f.Key.Identifier));

    private static List<TopoValue> DriveValues(SensorCatalog catalog, string? hardwareId)
    {
        var values = new List<TopoValue>();
        if (hardwareId is null)
        {
            return values;
        }
        if (StorageNames.Find(catalog.Sensors.Where(s => s.HardwareIdentifier == hardwareId), StorageNames.Temperature, SensorKind.Temperature) is { } temp)
        {
            values.Add(new TopoValue("温度", temp.Key.Identifier, SensorKind.Temperature));
        }
        if (Sensor(catalog, hardwareId, "Used Space", SensorKind.Load) is { } used)
        {
            values.Add(new TopoValue("使用率", used.Key.Identifier, SensorKind.Load));
        }
        return values;
    }

    private static SensorInfo? Sensor(SensorCatalog catalog, string hardwareId, string name, SensorKind kind) =>
        catalog.Sensors.FirstOrDefault(s => s.HardwareIdentifier == hardwareId && s.Kind == kind && s.LhmName == name);

    private static bool SameName(string? a, string? b) =>
        a is { Length: > 0 } && b is { Length: > 0 } && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Join(string separator, params string?[] parts) =>
        string.Join(separator, parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    /// <summary>容量を、1024 進で GB か TB にして出す(1000 GB 以上は TB)。値が無ければ「取得できません」。</summary>
    public static string Capacity(long? bytes)
    {
        if (bytes is not { } b || b <= 0)
        {
            return Unknown;
        }
        var gb = b / 1073741824.0;
        return gb >= 1000
            ? (gb / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " TB"
            : gb.ToString(gb >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture) + " GB";
    }
}
