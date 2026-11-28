// WMI から静的な情報(型番・コア数・メモリ・ドライブ・OS)を読む。項目は名指しで取り、全項目の取得はしない。
// PC を特定できる項目は問い合わせに含めない。PawnIO は LHM 自身の判定を読むだけ。
using System.Globalization;
using System.Management;
using RigSight.Core.Model;
using Serilog;

namespace RigSight.Sensors;

public sealed class StaticInfoReader(ILogger log) : IStaticInfoSource
{
    private const string Cimv2 = @"root\CIMV2";
    private const string StorageNs = @"root\Microsoft\Windows\Storage";

    public StaticInfo Read()
    {
        var errors = new Dictionary<string, string>();

        var cpus = Section("Cpu", errors, () => Query(Cimv2, "Win32_Processor",
            ["Name", "NumberOfCores", "NumberOfLogicalProcessors", "MaxClockSpeed", "L2CacheSize", "L3CacheSize"],
            o => new CpuSpec(Str(o, "Name"), Int(o, "NumberOfCores"), Int(o, "NumberOfLogicalProcessors"),
                Int(o, "MaxClockSpeed"), Long(o, "L2CacheSize"), Long(o, "L3CacheSize"))));

        var gpus = Section("Gpu", errors, () => Query(Cimv2, "Win32_VideoController",
            ["Name", "DriverVersion", "DriverDate"],
            o => new GpuSpec(Str(o, "Name"), Str(o, "DriverVersion"), Date(o, "DriverDate"))));

        var boards = Section("Board", errors, () => Query(Cimv2, "Win32_BaseBoard",
            ["Manufacturer", "Product", "Version"],
            o => new BoardSpec(Str(o, "Manufacturer"), Str(o, "Product"), Str(o, "Version"))));

        var bios = Section("Bios", errors, () => Query(Cimv2, "Win32_BIOS",
            ["SMBIOSBIOSVersion", "ReleaseDate"],
            o => new BiosSpec(Str(o, "SMBIOSBIOSVersion"), Date(o, "ReleaseDate"))));

        var memory = Section("Memory", errors, () => Query(Cimv2, "Win32_PhysicalMemory",
            ["DeviceLocator", "BankLabel", "Capacity", "Speed", "ConfiguredClockSpeed", "Manufacturer", "PartNumber"],
            o => new MemoryModuleSpec(Str(o, "DeviceLocator"), Str(o, "BankLabel"), Long(o, "Capacity"),
                Int(o, "Speed"), Int(o, "ConfiguredClockSpeed"), Str(o, "Manufacturer"), Str(o, "PartNumber"))));

        var disks = Section("Disks", errors, () => Query(StorageNs, "MSFT_PhysicalDisk",
            ["FriendlyName", "Size", "BusType", "FirmwareVersion", "MediaType"],
            o => new DiskSpec(Str(o, "FriendlyName"), Long(o, "Size"), Int(o, "BusType"),
                Str(o, "FirmwareVersion"), Int(o, "MediaType"))));

        var os = Section("Os", errors, () => Query(Cimv2, "Win32_OperatingSystem",
            ["Caption", "Version", "BuildNumber"],
            o => new OsSpec(Str(o, "Caption"), Str(o, "Version"), Str(o, "BuildNumber"))));

        return new StaticInfo(cpus, gpus, boards.FirstOrDefault(), bios.FirstOrDefault(), memory, disks, os.FirstOrDefault(), errors);
    }

    public PawnIoState ReadPawnIo()
    {
        try
        {
            var installed = LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled;
            var version = installed ? LibreHardwareMonitor.PawnIo.PawnIo.Version?.ToString() : null;
            return new PawnIoState(installed, version);
        }
#pragma warning disable CA1031 // 状態が読めないだけでアプリを止めない。未導入として扱い applog に書く
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Warning(ex, "PawnIO の導入状態を読めませんでした");
            return new PawnIoState(false, null);
        }
    }

    /// <summary>名前に PawnIO を含むシステムドライバの Name と State(採取用)。</summary>
    public IReadOnlyList<(string Name, string State)> ReadPawnIoDrivers() =>
        Query(Cimv2, "Win32_SystemDriver", ["Name", "State"],
            o => (Str(o, "Name") ?? "", Str(o, "State") ?? ""), "Name LIKE '%PawnIO%'");

    private List<T> Section<T>(string key, Dictionary<string, string> errors, Func<List<T>> read)
    {
        try
        {
            return read();
        }
#pragma warning disable CA1031 // 1つの欄の失敗を他の欄へ広げない(仕様書 9.5)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Warning(ex, "WMI の {Section} を読めませんでした", key);
            var message = ex.Message;
            var i = message.IndexOfAny(['\r', '\n']);
            errors[key] = i < 0 ? message : message[..i];
            return [];
        }
    }

    private static List<T> Query<T>(string ns, string cls, string[] columns, Func<ManagementBaseObject, T> map, string? where = null)
    {
        var text = $"SELECT {string.Join(", ", columns)} FROM {cls}" + (where is null ? "" : $" WHERE {where}");
        using var searcher = new ManagementObjectSearcher(new ManagementScope(ns), new ObjectQuery(text));
        using var results = searcher.Get();
        var list = new List<T>();
        foreach (var o in results)
        {
            using (o)
            {
                list.Add(map(o));
            }
        }
        return list;
    }

    private static string? Str(ManagementBaseObject o, string name)
    {
        var s = o[name]?.ToString()?.Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }

    private static int? Int(ManagementBaseObject o, string name) =>
        o[name] is { } v ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : null;

    private static long? Long(ManagementBaseObject o, string name) =>
        o[name] is { } v ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : null;

    private static DateTime? Date(ManagementBaseObject o, string name)
    {
        var raw = o[name];
        if (raw is DateTime dt)
        {
            return dt;
        }
        var s = raw?.ToString();
        if (string.IsNullOrEmpty(s))
        {
            return null;
        }
        try
        {
            return ManagementDateTimeConverter.ToDateTime(s);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
