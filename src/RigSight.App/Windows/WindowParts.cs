// 小窓とオーバーレイで共通の小物: 値の参照の表示名と種類、オーバーレイの中に描く小さい折れ線(点の列から線を引く)。
// 折れ線は目盛り無し・値なしで線を切る。小窓の行は Controls の Sparkline を使う。
using System.Windows;
using System.Windows.Media;
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Sampling;

namespace RigSight.App.Windows;

internal static class RefText
{
    /// <summary>値の参照の表示名。役割の ID と合成の鍵は役割の名前、センサーの鍵は別名か LHM の名前。</summary>
    public static string DisplayName(SensorCatalog catalog, string valueRef)
    {
        if (RoleOf(valueRef) is { } role)
        {
            return role.Label;
        }
        return catalog.DisplayName(new SensorKey(valueRef));
    }

    /// <summary>値の種類。今の一覧にあればその種類、無ければ役割の種類、どちらも無ければ Other。</summary>
    public static SensorKind KindOf(SensorCatalog catalog, string valueRef) =>
        catalog.Resolve(valueRef) is { } key && catalog.Find(key) is { } info ? info.Kind
        : RoleOf(valueRef)?.Kind ?? SensorKind.Other;

    private static RoleDefinition? RoleOf(string valueRef) =>
        Roles.Find(valueRef)
        ?? (valueRef.StartsWith(SensorKey.SyntheticPrefix, StringComparison.Ordinal) ? Roles.Find(valueRef[SensorKey.SyntheticPrefix.Length..]) : null);
}

internal static class SparkDrawing
{
    /// <summary>直近 seconds 秒の点を rect の中に折れ線で描く。値なしの点で線を切る。点が2つ未満なら描かない。</summary>
    public static void Draw(DrawingContext dc, Rect rect, IReadOnlyList<SeriesPoint> points, double seconds, Pen pen)
    {
        if (points.Count < 2)
        {
            return;
        }
        var end = points[^1].UtcAt;
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        foreach (var p in points)
        {
            if (p.Value is { } v && double.IsFinite(v))
            {
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
        }
        if (!double.IsFinite(min))
        {
            return;
        }
        var span = max - min;
        var inset = pen.Thickness / 2;
        var top = rect.Top + inset;
        var height = Math.Max(0, rect.Height - pen.Thickness);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var open = false;
            foreach (var p in points)
            {
                if (p.Value is not { } v || !double.IsFinite(v))
                {
                    open = false;
                    continue;
                }
                var age = (end - p.UtcAt).TotalSeconds;
                if (age > seconds)
                {
                    continue;
                }
                var x = rect.Right - age / seconds * rect.Width;
                var y = span <= 0 ? top + height / 2 : top + (max - v) / span * height;
                if (open)
                {
                    ctx.LineTo(new Point(x, y), true, false);
                }
                else
                {
                    ctx.BeginFigure(new Point(x, y), false, false);
                    open = true;
                }
            }
        }
        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    public static Pen MakePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }
}
