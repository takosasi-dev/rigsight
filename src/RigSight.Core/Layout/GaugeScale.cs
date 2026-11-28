// 円弧ゲージ・丸型計器・テープの範囲と目盛りの計算(仕様書 9.15・FR-60)。描画はしない。
// 針は最小 -135 度〜最大 +135 度(0 度が真上)で、範囲の外は端で止める。既定の範囲が無い種類は null(大きい数字で出す)。
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Layout;

/// <param name="TapePxPerUnit">テープで値 1 あたりの px。</param>
public sealed record GaugeSpec(
    double Min, double Max,
    double DialMajor, double DialMinor,
    double TapePxPerUnit, double TapeMajor, double TapeMinor);

public readonly record struct GaugeTick(double Value, bool Major);

/// <param name="OffsetPx">テープの中央からの距離。正は中央より上(大きい値)。</param>
public readonly record struct TapeTick(double Value, double OffsetPx, bool Major);

public static class GaugeScale
{
    public const double MinAngle = -135;
    public const double MaxAngle = 135;
    /// <summary>範囲を変えたときのテープの px の式(156 ÷ (範囲 × 0.3))の 156。</summary>
    public const double TapeVisiblePx = 156;

    private static readonly GaugeSpec Temperature = new(20, 110, 10, 5, 6, 5, 1);
    private static readonly GaugeSpec Percent = new(0, 100, 10, 5, 2.5, 10, 2);
    private static readonly GaugeSpec Clock = new(0, 6000, 1000, 500, 0.06, 500, 100);
    private static readonly GaugeSpec Power = new(0, 300, 50, 25, 0.5, 50, 10);
    private static readonly GaugeSpec Fan = new(0, 3000, 500, 250, 0.05, 500, 100);

    /// <summary>9.15 の表の既定。表に無い種類は null。</summary>
    public static GaugeSpec? Default(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => Temperature,
        SensorKind.Load or SensorKind.Control or SensorKind.Level => Percent,
        SensorKind.Clock => Clock,
        SensorKind.Power => Power,
        SensorKind.Fan => Fan,
        _ => null,
    };

    /// <summary>保存してよい範囲か(最小 &lt; 最大。FR-60)。</summary>
    public static bool IsValidRange(double min, double max) =>
        double.IsFinite(min) && double.IsFinite(max) && min < max;

    /// <summary>
    /// カードの範囲(gaugeRanges の項目)を当てた物。範囲が無い・正しくない・既定と同じなら既定。
    /// 既定の範囲が無い種類は、範囲が書かれていても null(大きい数字で出す)。
    /// </summary>
    public static GaugeSpec? For(SensorKind kind, GaugeRange? custom)
    {
        var spec = Default(kind);
        if (spec is null || custom is null || !IsValidRange(custom.Min, custom.Max)
            || (custom.Min == spec.Min && custom.Max == spec.Max))
        {
            return spec;
        }
        return Custom(custom.Min, custom.Max);
    }

    /// <summary>範囲を変えたときの間隔(9.15 の最後の段落)。大きい目盛り = 範囲 ÷ 10 を 1・2・5 × 10^n の近い方に丸めた値。</summary>
    public static GaugeSpec Custom(double min, double max)
    {
        if (!IsValidRange(min, max))
        {
            throw new ArgumentException("最小は最大より小さくしてください", nameof(min));
        }
        var range = max - min;
        var major = NiceStep(range / 10);
        var minor = major / 5;
        return new GaugeSpec(min, max, major, minor, TapeVisiblePx / (range * 0.3), major, minor);
    }

    /// <summary>1・2・5・10 × 10^n のうち、いちばん近い値(ちょうど中間なら大きい方)。</summary>
    public static double NiceStep(double raw)
    {
        if (!double.IsFinite(raw) || raw <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(raw));
        }
        var pow = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var f = raw / pow;
        double nice = f < 1.5 ? 1 : f < 3.5 ? 2 : f < 7.5 ? 5 : 10;
        return nice * pow;
    }

    /// <summary>針の角度(度)。範囲の外は端で止める。</summary>
    public static double Angle(GaugeSpec spec, double value)
    {
        var v = Math.Clamp(value, spec.Min, spec.Max);
        return MinAngle + (MaxAngle - MinAngle) * (v - spec.Min) / (spec.Max - spec.Min);
    }

    /// <summary>丸型計器の目盛り(最小から最大まで)。</summary>
    public static IReadOnlyList<GaugeTick> DialTicks(GaugeSpec spec) =>
        Ticks(spec.Min, spec.Max, spec.DialMajor, spec.DialMinor);

    /// <summary>
    /// テープの目盛り。値(範囲の外は端に止めた値)を中央にして、高さの半分に入る物だけを返す。目盛りは範囲の中だけ。
    /// </summary>
    public static IReadOnlyList<TapeTick> TapeTicks(GaugeSpec spec, double value, double heightPx)
    {
        var center = Math.Clamp(value, spec.Min, spec.Max);
        var half = heightPx / 2 / spec.TapePxPerUnit;
        var lo = Math.Max(spec.Min, center - half);
        var hi = Math.Min(spec.Max, center + half);
        return [.. Ticks(lo, hi, spec.TapeMajor, spec.TapeMinor)
            .Select(t => new TapeTick(t.Value, (t.Value - center) * spec.TapePxPerUnit, t.Major))];
    }

    private static List<GaugeTick> Ticks(double min, double max, double major, double minor)
    {
        const double eps = 1e-9;
        var list = new List<GaugeTick>();
        var first = (long)Math.Ceiling(min / minor - eps);
        var last = (long)Math.Floor(max / minor + eps);
        for (var n = first; n <= last; n++)
        {
            var value = Math.Round(n * minor, 9);
            var r = value / major;
            list.Add(new GaugeTick(value, Math.Abs(r - Math.Round(r)) < 1e-6));
        }
        return list;
    }
}
