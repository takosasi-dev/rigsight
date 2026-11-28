// オーバーレイの値ごとの単位の換算(仕様書 9.17・FR-80・D-27)。表示だけを換算し、元の値は変えない。
// MB・GB・TB と KB/s・MB/s は 1024 進、Mbps は B/s × 8 ÷ 1,000,000。Auto は 9.3 の単位で、桁は呼び側の指定。
using RigSight.Core.Model;

namespace RigSight.Core.Format;

public static class UnitConvert
{
    public const string Auto = "Auto";
    public const int MaxDecimals = 2;

    /// <summary>その種類で選べる単位。先頭は必ず Auto。</summary>
    public static IReadOnlyList<string> UnitsFor(SensorKind kind) => kind switch
    {
        SensorKind.Clock => [Auto, "GHz"],
        SensorKind.Voltage => [Auto, "mV"],
        SensorKind.Data => [Auto, "MB", "TB"],
        SensorKind.SmallData => [Auto, "GB"],
        SensorKind.Throughput => [Auto, "KB/s", "MB/s", "Mbps"],
        _ => [Auto],
    };

    /// <summary>
    /// 換算した値の文字列と単位。その種類で選べない単位は Auto として扱う。桁は 0〜2 に丸める。値なしは (「—」, "")。
    /// </summary>
    public static (string Value, string Unit) Format(SensorKind kind, double? value, string unit, int decimals)
    {
        decimals = Math.Clamp(decimals, 0, MaxDecimals);
        if (value is not { } v || !double.IsFinite(v))
        {
            return (ValueFormat.NoValue, "");
        }
        double? converted = (kind, unit) switch
        {
            (SensorKind.Clock, "GHz") => v / 1000,
            (SensorKind.Voltage, "mV") => v * 1000,
            (SensorKind.Data, "MB") => v * 1024,
            (SensorKind.Data, "TB") => v / 1024,
            (SensorKind.SmallData, "GB") => v / 1024,
            (SensorKind.Throughput, "KB/s") => v / 1024,
            (SensorKind.Throughput, "MB/s") => v / (1024 * 1024),
            (SensorKind.Throughput, "Mbps") => v * 8 / 1_000_000,
            _ => null,
        };
        return converted is { } c
            ? (ValueFormat.Number(c, decimals), unit)
            : ValueFormat.Split(kind, v, decimals);
    }
}
