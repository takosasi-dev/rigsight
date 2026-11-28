// 丸型計器(航空計器のスキン。画面設計書 5.2)。モックアップの座標(viewBox 120)を 128 px に拡大して描く。
// 範囲の最小を -135 度、最大を +135 度(0 度が真上・時計回り)。針はいちばん上の層で、300 ms で動く。
using System.Windows;
using System.Windows.Media;

namespace RigSight.App.Controls;

public class RoundDial : ValuePart
{
    private const double Box = 128, View = 120;

    protected override TimeSpan Motion => TimeSpan.FromMilliseconds(300);

    /// <summary>針の角度(度)。範囲の外は端で止める。範囲が無ければ -135。</summary>
    internal static double AngleFor(double value, double min, double max)
    {
        if (!(max > min) || !double.IsFinite(value))
        {
            return -135;
        }
        var t = Math.Clamp((value - min) / (max - min), 0, 1);
        return -135 + 270 * t;
    }

    /// <summary>中心 c・半径 r・角度 a(0 が真上・時計回り)の点。</summary>
    internal static Point OnCircle(Point c, double r, double angleDeg)
    {
        var a = angleDeg * Math.PI / 180;
        return new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
    }

    protected override Size MeasureOverride(Size availableSize) => new(Box * TextScale, Box * TextScale);

    /// <summary>文字の箱が 1 px より深く重なるか(字の左右の余白の分は許す)。</summary>
    private static bool Overlaps(Rect a, Rect b) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > 1 && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > 1;

    protected override void OnRender(DrawingContext dc)
    {
        var k = Box / View * TextScale;
        Point P(double x, double y) => new(x * k, y * k);
        var c = P(60, 60);
        var ink = Res("Brush.Dial.Ink");

        // 枠とねじ
        dc.DrawRoundedRectangle(Res("Brush.Dial.Bezel"), MakePen(Res("Brush.Dial.BezelStroke"), LinePx(1)),
            new Rect(P(1, 1), P(119, 119)), 12 * k, 12 * k);
        var screw = Res("Brush.Dial.Screw");
        foreach (var (x, y) in new[] { (11.0, 11.0), (109.0, 11.0), (11.0, 109.0), (109.0, 109.0) })
        {
            dc.DrawEllipse(screw, null, P(x, y), 2.6 * k, 2.6 * k);
        }

        // 文字盤
        dc.DrawEllipse(Res("Brush.Dial.Face"), MakePen(Res("Brush.Dial.FaceStroke"), LinePx(2)), c, 53 * k, 53 * k);

        var endLabels = new List<Rect>();
        if (Gauge is { } g && g.Max > g.Min)
        {
            // 色の帯(FR-61)。半径 48・太さ 4
            foreach (var band in g.Bands)
            {
                var from = AngleFor(Math.Min(band.From, band.To), g.Min, g.Max);
                var to = AngleFor(Math.Max(band.From, band.To), g.Min, g.Max);
                if (to - from > 0.1)
                {
                    var pen = MakePen(Res(band.Danger ? "Brush.Danger" : "Brush.Warn"), 4 * k);
                    dc.DrawGeometry(null, pen, ArcGauge.Arc(c, 48 * k, from, to));
                }
            }

            // 目盛り(大 50 → 42、小 50 → 46、線 1.4 px)と数字(半径 34、11 px・SemiBold)
            var tick = MakePen(ink, LinePx(1.4));
            var numberFace = NumberTypeface(FontWeights.SemiBold);
            var numberSize = Num("Type.Small", 11);
            foreach (var v in Steps(g.Min, g.Max, g.MinorStep).Concat(Steps(g.Min, g.Max, g.MajorStep)).Distinct())
            {
                var major = IsMultiple(v, g.MajorStep);
                var a = AngleFor(v, g.Min, g.Max);
                dc.DrawLine(tick, OnCircle(c, 50 * k, a), OnCircle(c, (major ? 42 : 46) * k, a));
                if (major)
                {
                    var label = Text(TickText(v), numberFace, numberSize, ink);
                    var at = OnCircle(c, 34 * k, a);
                    // 文字の箱は上下の余白を含むので、見える高さ(大きさの 0.7)で重なりを見る
                    var box = new Rect(at.X - label.WidthIncludingTrailingWhitespace / 2, at.Y - label.Height / 2, label.WidthIncludingTrailingWhitespace, label.Height);
                    dc.DrawText(label, box.TopLeft);
                    if (a <= -134.9 || a >= 134.9)
                    {
                        var ink0 = numberSize * 0.7;
                        endLabels.Add(new Rect(box.X, at.Y - ink0 / 2, box.Width, ink0));
                    }
                }
            }
        }

        // ラベル(中心から下 20)。最小・最大の目盛りの数字に重なるほど長いときは単位だけにする
        var captionBrush = Res("Brush.Dial.Caption");
        var captionSize = Num("Type.Small", 11);
        var caption = string.IsNullOrEmpty(DialCaption) ? Unit : DialCaption;
        if (!string.IsNullOrEmpty(caption))
        {
            var text = Text(caption, "Font.Body", captionSize, captionBrush);
            if (!string.IsNullOrEmpty(Unit) && endLabels.Any(r => Overlaps(r, CaptionRect(text))))
            {
                text = Text(Unit, "Font.Body", captionSize, captionBrush);
            }
            dc.DrawText(text, CaptionRect(text).TopLeft);
        }
        Rect CaptionRect(FormattedText t) =>
            new(c.X - t.WidthIncludingTrailingWhitespace / 2, c.Y + 20 * k - t.Height / 2, t.WidthIncludingTrailingWhitespace, t.Height);

        // 現在値(中心から下 36、12 px・等幅)
        var value = Text(ShownText, "Font.Mono", Num("Type.Caption", 12), ink);
        dc.DrawText(value, new Point(c.X - value.WidthIncludingTrailingWhitespace / 2, c.Y + 36 * k - value.Height / 2));

        // 針(上 44・下 6、太さ 2.6、端は丸)。値なしは針を描かない
        if (HasShownValue && Gauge is { } spec)
        {
            var a = AngleFor(ShownValue, spec.Min, spec.Max);
            dc.DrawLine(MakePen(ink, LinePx(2.6), PenLineCap.Round), OnCircle(c, -6 * k, a), OnCircle(c, 44 * k, a));
        }
        dc.DrawEllipse(Res("Brush.Dial.Hub"), MakePen(ink, LinePx(1)), c, 5 * k, 5 * k);
    }
}
