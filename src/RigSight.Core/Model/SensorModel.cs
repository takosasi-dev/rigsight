// センサーの鍵・区分・種類・1回の取得結果など、全体で共有する基本の型。
// 仕様書 9.2 の形をそのまま置く。LHM・WPF・WMI には依存しない。
namespace RigSight.Core.Model;

public readonly record struct SensorKey(string Identifier)
{
    public const string SyntheticPrefix = "rigsight:";
    public bool IsSynthetic => Identifier.StartsWith(SyntheticPrefix, StringComparison.Ordinal);
    public override string ToString() => Identifier;
}

public enum DeviceKind { Cpu, Gpu, Motherboard, Memory, Storage }

public enum SensorKind
{
    Temperature, Load, Clock, Voltage, Current, Power, Fan, Control, Level,
    Data, SmallData, Throughput, Frequency, Factor, TimeSpan, Other,
    /// <summary>FPS(合成の値だけ。末尾に足した)。</summary>
    FrameRate,
    /// <summary>フレーム時間 ms(合成の値だけ)。</summary>
    FrameTime,
}

public sealed record SensorInfo(
    SensorKey Key,
    DeviceKind Device,
    string HardwareName,
    string HardwareIdentifier,
    SensorKind Kind,
    string LhmName,
    int Index)
{
    /// <summary>LHM の HardwareType の名前(GpuNvidia など)。外付け GPU の判定に使う。</summary>
    public string HardwareType { get; init; } = "";

    /// <summary>LHM の SensorType の名前そのまま。Kind が Other のときに元の種類を知るために持つ。</summary>
    public string LhmSensorType { get; init; } = "";
}

public sealed record SampleBatch(DateTime UtcAt, IReadOnlyDictionary<SensorKey, double?> Values);

public sealed record DeviceStatus(DeviceKind Device, bool Opened, string? ErrorFirstLine);

public interface ISensorSource : IDisposable
{
    IReadOnlyList<DeviceStatus> Open();
    IReadOnlyList<SensorInfo> Sensors { get; }
    SampleBatch Read(DateTime utcNow);
    /// <summary>全区分を閉じて開き直す。戻り値は区分ごとの成否。</summary>
    IReadOnlyList<DeviceStatus> Rescan();
}

public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}
