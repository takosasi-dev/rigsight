// センサーの種類ごとの単位・桁・日本語名と、値の文字列(仕様書 9.3・FR-17・E-29)。
// 値なし(null・NaN・無限大)は「—」。数字は InvariantCulture。Throughput は KB/s・MB/s に、TimeSpan は h:mm:ss に直す。
using System.Globalization;
using RigSight.Core.Model;

namespace RigSight.Core.Format;

public static class ValueFormat
{
    public const string NoValue = "—";

    private static readonly string[] FixedFormats = ["F0", "F1", "F2", "F3"];
    private static readonly string[] ThroughputUnits = ["B/s", "KB/s", "MB/s"];

    /// <summary>9.3 の単位。Throughput は換算前の B/s、単位の無い種類は空文字。</summary>
    public static string Unit(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => "°C",
        SensorKind.Load or SensorKind.Control or SensorKind.Level => "%",
        SensorKind.Clock => "MHz",
        SensorKind.Voltage => "V",
        SensorKind.Current => "A",
        SensorKind.Power => "W",
        SensorKind.Fan => "RPM",
        SensorKind.Data => "GB",
        SensorKind.SmallData => "MB",
        SensorKind.Throughput => "B/s",
        SensorKind.Frequency => "Hz",
        SensorKind.FrameRate => "fps",
        SensorKind.FrameTime => "ms",
        _ => "",
    };

    public static string KindLabel(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => "温度",
        SensorKind.Load => "使用率",
        SensorKind.Clock => "クロック",
        SensorKind.Voltage => "電圧",
        SensorKind.Current => "電流",
        SensorKind.Power => "電力",
        SensorKind.Fan => "ファン",
        SensorKind.Control => "制御",
        SensorKind.Level => "レベル",
        SensorKind.Data or SensorKind.SmallData => "データ量",
        SensorKind.Throughput => "転送速度",
        SensorKind.Frequency => "周波数",
        SensorKind.Factor => "係数",
        SensorKind.TimeSpan => "時間",
        SensorKind.FrameRate => "フレームレート",
        SensorKind.FrameTime => "フレーム時間",
        _ => "その他",
    };

    /// <summary>小数点以下の桁数。TimeSpan は h:mm:ss なので 0。</summary>
    public static int Decimals(SensorKind kind) => kind switch
    {
        SensorKind.Clock or SensorKind.Fan or SensorKind.Control or SensorKind.SmallData
            or SensorKind.Frequency or SensorKind.TimeSpan or SensorKind.FrameRate => 0,
        SensorKind.Current or SensorKind.Data => 2,
        SensorKind.Voltage or SensorKind.Factor => 3,
        _ => 1,
    };

    /// <summary>値だけの文字列(Throughput は換算後の数字)。</summary>
    public static string Format(SensorKind kind, double? value) => Split(kind, value).Value;

    /// <summary>「63.0 °C」の形。単位の無い種類と値なしは値だけ。</summary>
    public static string FormatWithUnit(SensorKind kind, double? value)
    {
        var (text, unit) = Split(kind, value);
        return unit.Length == 0 ? text : text + " " + unit;
    }

    /// <summary>値の文字列と、その値に合う単位(Throughput は値で変わる)。値なしは (「—」, "")。</summary>
    public static (string Value, string Unit) Split(SensorKind kind, double? value) =>
        Split(kind, value, Decimals(kind));

    internal static (string Value, string Unit) Split(SensorKind kind, double? value, int decimals)
    {
        if (value is not { } v || !double.IsFinite(v))
        {
            return (NoValue, "");
        }
        switch (kind)
        {
            case SensorKind.Throughput:
                var i = 0;
                while (Math.Abs(v) >= 1024 && i < ThroughputUnits.Length - 1)
                {
                    v /= 1024;
                    i++;
                }
                return (Number(v, decimals), ThroughputUnits[i]);
            case SensorKind.TimeSpan:
                return (Duration(v), "");
            default:
                return (Number(v, decimals), Unit(kind));
        }
    }

    internal static string Number(double value, int decimals)
    {
        decimals = Math.Clamp(decimals, 0, FixedFormats.Length - 1);
        var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0)
        {
            rounded = 0; // -0.0 を「0.0」にする
        }
        return rounded.ToString(FixedFormats[decimals], CultureInfo.InvariantCulture);
    }

    private static string Duration(double seconds)
    {
        var total = (long)Math.Round(Math.Abs(seconds), MidpointRounding.AwayFromZero);
        var text = string.Create(CultureInfo.InvariantCulture, $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}");
        return seconds < 0 && total > 0 ? "-" + text : text;
    }
}
