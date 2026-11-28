// 履歴のグラフをキーボードだけで拡大・移動する: 左右で範囲の 4 分の 1 ずつ動かし、+ と - で半分・倍にする。
// 右は今の時刻より先へ行かない。長さは RangeHistory.MinSpan から maxSpan(読める上限)まで。
using System.Windows.Input;

namespace RigSight.App.Pages.History;

public enum ChartKeyAction { None, PanLeft, PanRight, ZoomIn, ZoomOut }

public static class ChartKeys
{
    /// <summary>押したキーの意味。+ と - は Shift の有無を問わない(JIS 配列の + は Shift 付き)。</summary>
    public static ChartKeyAction ActionOf(Key key) => key switch
    {
        Key.Left => ChartKeyAction.PanLeft,
        Key.Right => ChartKeyAction.PanRight,
        Key.OemPlus or Key.Add => ChartKeyAction.ZoomIn,
        Key.OemMinus or Key.Subtract => ChartKeyAction.ZoomOut,
        _ => ChartKeyAction.None,
    };

    /// <summary>次の範囲(UTC)。動かせない(端・最短・最長)ときは null。</summary>
    public static (DateTime FromUtc, DateTime ToUtc)? Next(ChartKeyAction action, DateTime fromUtc, DateTime toUtc, DateTime nowUtc, TimeSpan maxSpan)
    {
        var span = toUtc - fromUtc;
        if (span <= TimeSpan.Zero)
        {
            return null;
        }
        var middle = fromUtc + span / 2;
        (DateTime From, DateTime To) next = action switch
        {
            ChartKeyAction.PanLeft => (fromUtc - span / 4, toUtc - span / 4),
            ChartKeyAction.PanRight => (fromUtc + span / 4, toUtc + span / 4),
            ChartKeyAction.ZoomIn when span > RangeHistory.MinSpan => RangeHistory.Widen(middle - span / 4, middle + span / 4, RangeHistory.MinSpan),
            ChartKeyAction.ZoomOut when span < maxSpan => Clamp(middle - span, middle + span, maxSpan),
            _ => (fromUtc, toUtc),
        };
        // 右の端は今の時刻。越える分は長さを保って左へ戻す
        if (next.To > nowUtc && action != ChartKeyAction.PanLeft)
        {
            var length = next.To - next.From;
            next = (nowUtc - length, nowUtc);
        }
        return next == (fromUtc, toUtc) ? null : next;
    }

    private static (DateTime, DateTime) Clamp(DateTime from, DateTime to, TimeSpan max)
    {
        if (to - from <= max)
        {
            return (from, to);
        }
        var middle = from + (to - from) / 2;
        return (middle - max / 2, middle - max / 2 + max);
    }
}
