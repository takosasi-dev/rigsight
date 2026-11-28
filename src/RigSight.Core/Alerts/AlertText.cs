// アラートの通知の文面(仕様書 9.8)と、そこに入れる数値の書式(9.3 の単位と桁)。
// 書式の表は Format.ValueFormat(担当 A)と同じ物を小さく持つ。統合のときに1つにまとめてよい。
using System.Globalization;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Alerts;

public static class AlertText
{
    public const string Title = "RigSight アラート";

    public static string Body(string displayName, Comparison comparison, double threshold, int sustainSeconds, double value, SensorKind? kind) =>
        $"{displayName} が {Value(threshold, kind)} {(comparison == Comparison.GreaterOrEqual ? "以上" : "以下")}の状態が {sustainSeconds} 秒続いています(現在 {Value(value, kind)})";

    /// <summary>9.3 の桁で数値と単位をつなげる(間に空白を入れない)。種類が分からなければ小数1桁で単位なし。</summary>
    public static string Value(double v, SensorKind? kind)
    {
        static string F(double x, string format) => x.ToString(format, CultureInfo.InvariantCulture);
        return kind switch
        {
            SensorKind.Temperature => F(v, "0.0") + "°C",
            SensorKind.Load => F(v, "0.0") + "%",
            SensorKind.Clock => F(v, "0") + "MHz",
            SensorKind.Voltage => F(v, "0.000") + "V",
            SensorKind.Current => F(v, "0.00") + "A",
            SensorKind.Power => F(v, "0.0") + "W",
            SensorKind.Fan => F(v, "0") + "RPM",
            SensorKind.Control => F(v, "0") + "%",
            SensorKind.Level => F(v, "0.0") + "%",
            SensorKind.Data => F(v, "0.00") + "GB",
            SensorKind.SmallData => F(v, "0") + "MB",
            SensorKind.Throughput => Throughput(v),
            SensorKind.Frequency => F(v, "0") + "Hz",
            SensorKind.Factor => F(v, "0.000"),
            SensorKind.TimeSpan => TimeSpanText(v),
            _ => F(v, "0.0"),
        };
    }

    // ponytail: 1024 で換算。担当 A の ValueFormat と食い違ったら統合で A に合わせる
    private static string Throughput(double bytesPerSecond)
    {
        var abs = Math.Abs(bytesPerSecond);
        var (value, unit) = abs >= 1024 * 1024 ? (bytesPerSecond / (1024 * 1024), "MB/s")
            : abs >= 1024 ? (bytesPerSecond / 1024, "KB/s")
            : (bytesPerSecond, "B/s");
        return value.ToString("0.0", CultureInfo.InvariantCulture) + unit;
    }

    private static string TimeSpanText(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return string.Create(CultureInfo.InvariantCulture, $"{(long)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}");
    }
}
