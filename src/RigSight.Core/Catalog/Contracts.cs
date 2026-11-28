// 値の参照(役割の ID かセンサーの鍵)と、センサーの一覧を引くための契約。
// ログ・アラート・セッション・画面は、SensorCatalog の実体ではなくこの契約だけを見る。
using RigSight.Core.Model;

namespace RigSight.Core.Catalog;

/// <summary>代表センサーの役割の ID(仕様書 9.4)。表に無い ID は読み込みで捨てる。</summary>
public static class RoleIds
{
    public const string CpuTemperature = "Cpu.Temperature";
    public const string CpuLoad = "Cpu.Load";
    public const string CpuPower = "Cpu.Power";
    public const string CpuClock = "Cpu.Clock";                       // 合成
    public const string CpuMaxCoreLoad = "Cpu.MaxCoreLoad";           // 合成
    public const string GpuTemperature = "Gpu.Temperature";
    public const string GpuHotSpot = "Gpu.HotSpot";
    public const string GpuLoad = "Gpu.Load";
    public const string GpuPower = "Gpu.Power";
    public const string GpuVramUsed = "Gpu.VramUsed";
    public const string GpuVramTotal = "Gpu.VramTotal";
    public const string MotherboardTemperature = "Motherboard.Temperature";
    public const string MotherboardFans = "Motherboard.Fans";         // 合成(一覧)
    public const string MemoryUsed = "Memory.Used";
    public const string MemoryLoad = "Memory.Load";
    public const string MemoryAvailable = "Memory.Available";
    public const string StorageDrives = "Storage.Drives";             // 合成(一覧)
    public const string StorageFirstTemperature = "Storage.FirstTemperature"; // 合成
    public const string FpsCurrent = "Fps.Current";                   // 合成(FPS の計測がオンで、取得元がある時だけ)
    public const string FpsLow1 = "Fps.Low1";                         // 合成(下位 1% の FPS)
    public const string FpsFrameTime = "Fps.FrameTime";               // 合成(フレーム時間の平均 ms)

    /// <summary>合成の役割のセンサーの鍵(rigsight:役割の ID)。</summary>
    public static SensorKey SyntheticKey(string roleId) => new(SensorKey.SyntheticPrefix + roleId);
}

/// <summary>今のセンサーの一覧を引く。再スキャンや別名の変更で作り直される(作り直しのたびに新しい実体)。</summary>
public interface ISensorDirectory
{
    /// <summary>実物のセンサーと、1つの値になる合成のセンサー(rigsight:Cpu.Clock など)。</summary>
    IReadOnlyList<SensorInfo> Sensors { get; }

    SensorInfo? Find(SensorKey key);

    /// <summary>別名があれば別名、無ければ LHM の名前。一覧に無い鍵は鍵の文字列そのまま。</summary>
    string DisplayName(SensorKey key);

    /// <summary>役割の ID → 今の代表センサーの鍵。手で選んだ物が自動より優先。未割り当ては null。</summary>
    SensorKey? Representative(string roleId);

    /// <summary>値の参照(役割の ID かセンサーの鍵)→ 鍵。役割が未割り当て、または一覧に無い鍵なら null。</summary>
    SensorKey? Resolve(string valueRef);

    /// <summary>代表センサーの役割のうち、1つの値として鍵が決まっている物の鍵(ログの既定の対象)。</summary>
    IReadOnlyList<SensorKey> RepresentativeKeys { get; }
}

/// <summary>ストレージの一覧の1行(Storage.Drives)。</summary>
public sealed record DriveRow(
    string HardwareIdentifier, string Name,
    double? TemperatureC, double? UsedSpacePct,
    double? RemainingLifePct, double? PercentageUsedPct);

/// <summary>ファンの一覧の1行(Motherboard.Fans)。</summary>
public sealed record FanRow(SensorKey Key, string Name, double Rpm);
