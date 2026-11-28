// 起動時と再スキャン時に1回だけ読む静的な情報(型番・コア数・メモリの挿さり方など)の型。
// PC を特定できる値(製造番号の類)は持たない。項目が取れないときは null。
namespace RigSight.Core.Model;

public sealed record CpuSpec(string? Name, int? Cores, int? Threads, int? MaxClockMhz, long? L2CacheKb, long? L3CacheKb);

public sealed record GpuSpec(string? Name, string? DriverVersion, DateTime? DriverDate);

public sealed record BoardSpec(string? Manufacturer, string? Product, string? Version);

public sealed record BiosSpec(string? Version, DateTime? ReleaseDate);

public sealed record MemoryModuleSpec(
    string? DeviceLocator, string? BankLabel, long? CapacityBytes,
    int? SpeedMts, int? ConfiguredSpeedMts, string? Manufacturer, string? PartNumber);

public sealed record DiskSpec(string? FriendlyName, long? SizeBytes, int? BusType, string? FirmwareVersion, int? MediaType);

public sealed record OsSpec(string? Caption, string? Version, string? BuildNumber);

public sealed record PawnIoState(bool Installed, string? Version);

/// <summary>Errors の鍵は Cpu / Gpu / Board / Bios / Memory / Disks / Os。値は理由の1行目。</summary>
public sealed record StaticInfo(
    IReadOnlyList<CpuSpec> Cpus,
    IReadOnlyList<GpuSpec> Gpus,
    BoardSpec? Board,
    BiosSpec? Bios,
    IReadOnlyList<MemoryModuleSpec> Memory,
    IReadOnlyList<DiskSpec> Disks,
    OsSpec? Os,
    IReadOnlyDictionary<string, string> Errors)
{
    public static StaticInfo Empty { get; } = new([], [], null, null, [], [], null, new Dictionary<string, string>());
}

public interface IStaticInfoSource
{
    StaticInfo Read();
    PawnIoState ReadPawnIo();
}

/// <summary>1プロセスの1回の読み取り。CpuTime100ns はカーネル時間とユーザー時間の合計。</summary>
public sealed record ProcessSample(long Pid, string Name, long CpuTime100ns, long WorkingSetBytes);

public interface IProcessSource
{
    IReadOnlyList<ProcessSample> Snapshot();
}

public enum PowerLine { Ac, Battery, Unknown }

public sealed record PowerSnapshot(PowerLine Line, bool HasBattery);
