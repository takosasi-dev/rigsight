// 円弧ゲージ(計器盤のスキン。画面設計書 5.1)。124 x 112 px、半径 48・太さ 9 の 270 度の円弧、端は丸。
// 地は Track、値は BrushKey。中央に値(24 px)、その下 4 px にラベル(11 px)。円弧は 200 ms で動く。
using System.Windows;
using System.Windows.Media;

namespace RigSight.App.Controls;

public class ArcGauge : ValuePart
{
    private const double W = 124, H = 112, Cx = 62, Cy = 58, Radius = 48, Thickness = 9;

    protected override TimeSpan Motion => TimeSpan.FromMilliseconds(200);

    protected override Size MeasureOverride(Size availableSize) => new(W * TextScale, H * TextScale);

    protected override void OnRender(DrawingContext dc)
    {
        var s = TextScale;
        var center = new Point(Cx * s, Cy * s);
        var r = Radius * s;
        var track = MakePen(Res("Brush.Track"), Thickness * s, PenLineCap.Round);
        dc.DrawGeometry(null, track, Arc(center, r, -135, 135));

        if (HasShownValue && Gauge is { } g && g.Max > g.Min)
        {
            var angle = RoundDial.AngleFor(ShownValue, g.Min, g.Max);
            if (angle > -134.5)
            {
                dc.DrawGeometry(null, MakePen(Res(BrushKey), Thickness * s, PenLineCap.Round), Arc(center, r, -135, angle));
            }
        }

        // 中央の値と単位、その下にラベル
        var typeface = NumberTypeface();
        var size = FontPx(24);
        var (shape, width, baseline) = NumberShape.Build(ShownText, typeface, size, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var unit = string.IsNullOrEmpty(Unit) ? null : Text(Unit, typeface, Num("Type.Small", 11), Res("Brush.Sub"));
        var label = string.IsNullOrEmpty(Label) ? null : Text(Label, "Font.Body", Num("Type.Small", 11), Res("Brush.Sub"));
        var cap = NumberShape.CapHeight(typeface, size);
        var total = width + (unit is null ? 0 : 2 + unit.WidthIncludingTrailingWhitespace);
        var labelHeight = label?.Height ?? 0;
        // 値の見える高さとラベルをまとめて、円の中心に縦の中央を合わせる
        var blockTop = center.Y - (cap + 4 + labelHeight) / 2;
        var valueBase = blockTop + cap;
        var x = center.X - total / 2;
        dc.PushTransform(new TranslateTransform(x, valueBase - baseline));
        dc.DrawGeometry(Res(BrushKey), null, shape);
        dc.Pop();
        if (unit is not null)
        {
            dc.DrawText(unit, new Point(x + width + 2, valueBase - unit.Baseline));
        }
        if (label is not null)
        {
            dc.DrawText(label, new Point(center.X - label.WidthIncludingTrailingWhitespace / 2, valueBase + 4));
        }
    }

    /// <summary>角度(0 が真上・時計回り)の a0 から a1 までの円弧。</summary>
    internal static Geometry Arc(Point c, double r, double a0, double a1)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(RoundDial.OnCircle(c, r, a0), false, false);
            ctx.ArcTo(RoundDial.OnCircle(c, r, a1), new Size(r, r), 0, a1 - a0 > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}
