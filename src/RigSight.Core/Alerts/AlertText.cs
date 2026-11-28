// アラートの通知の文面(仕様書 9.8)と、そこに入れる数値の書式。
// 単位と桁は Format.ValueFormat(9.3)の物を使い、通知の文面では数値と単位の間に空白を入れない。
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Alerts;

public static class AlertText
{
    public const string Title = "RigSight アラート";

    public static string Body(string displayName, Comparison comparison, double threshold, int sustainSeconds, double value, SensorKind? kind) =>
        $"{displayName} が {Value(threshold, kind)} {Word(comparison)}の状態が {sustainSeconds} 秒続いています(現在 {Value(value, kind)})";

    public static string Word(Comparison comparison) => comparison == Comparison.GreaterOrEqual ? "以上" : "以下";

    /// <summary>9.3 の桁で数値と単位をつなげる(間に空白を入れない)。種類が分からなければ小数1桁で単位なし。</summary>
    public static string Value(double v, SensorKind? kind)
    {
        var (text, unit) = ValueFormat.Split(kind ?? SensorKind.Other, v);
        return text + unit;
    }
}
