// 縦に流れるテープ(グラスコックピットのスキン。画面設計書 5.3)。幅 104、テープの本体は 80 x 155 で、その上 4 px に題を置く。
// 目盛りは右端から左へ、中央の枠に現在値。枠の上下 18 px にかかる目盛りの数字は出さない。変化の向きは直近 10 回の変化から。
using System.Windows;
using System.Windows.Media;

namespace RigSight.App.Controls;

public class Tape : ValuePart
{
    private const double Width0 = 104, BodyWidth = 80, BodyHeight = 155;
    private const double BoxX = 4, BoxY = 63, BoxW = 62, BoxH = 30, LabelGap = 18;
    private const int History = 10;

    private readonly Queue<double> _recent = new();

    protected override TimeSpan Motion => TimeSpan.FromMilliseconds(300);

    /// <summary>直近の値の数(変化 10 回分 = 11 個まで)。</summary>
    internal IReadOnlyCollection<double> Recent => _recent;

    /// <summary>目盛りの数字を出さない位置か(中央の枠の上下 18 px にかかる)。座標はテープの本体の中(倍率を掛ける前)。</summary>
    internal static bool IsLabelHidden(double labelTop, double labelBottom) =>
        labelBottom > BoxY - LabelGap && labelTop < BoxY + BoxH + LabelGap;

    /// <summary>変化の向きの線の長さ(上が正、px)。3 px 未満なら 0。</summary>
    internal static double TrendLength(IReadOnlyCollection<double> recent, double pxPerUnit)
    {
        if (recent.Count < 2)
        {
            return 0;
        }
        var length = (recent.Last() - recent.First()) * pxPerUnit * 3;
        return Math.Abs(length) < 3 ? 0 : length;
    }

    protected override void OnPartPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPartPropertyChanged(e);
        if (e.Property == ValueProperty && Value is double v && double.IsFinite(v))
        {
            _recent.Enqueue(v);
            while (_recent.Count > History + 1)
            {
                _recent.Dequeue();
            }
        }
    }

    private FormattedText Title() => Text(string.IsNullOrEmpty(DialCaption) ? Label : DialCaption, "Font.Mono", Num("Type.Small", 11), Res("Brush.Sub"));

    protected override Size MeasureOverride(Size availableSize)
    {
        var s = TextScale;
        return new Size(Width0 * s, Math.Ceiling(Title().Height + 4 + (BodyHeight + 1) * s));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var s = TextScale;
        var title = Title();
        dc.DrawText(title, new Point(0, 0));
        var top = Math.Ceiling(title.Height + 4);
        Point P(double x, double y) => new(x * s, top + y * s);

        var body = new Rect(P(0, 0), P(BodyWidth, BodyHeight));
        var strokePx = LinePx(1);
        dc.DrawRectangle(Res("Brush.Tape.Bg"), null, body);

        var color = Res(BrushKey);
        var g = Gauge;
        var px = g is { TapePxPerUnit: > 0 } ? g.TapePxPerUnit : 1;
        var center = BoxY + BoxH / 2;
        var v = HasShownValue ? ShownValue : g is null ? 0 : (g.Min + g.Max) / 2;
        double Y(double t) => center - (t - v) * px;

        dc.PushClip(new RectangleGeometry(body));
        if (g is not null && g.Max > g.Min)
        {
            var lo = Math.Max(g.Min, v - (center + 20) / px);
            var hi = Math.Min(g.Max, v + (BodyHeight - center + 20) / px);

            // 色の帯(FR-61)。数字と目盛りの間に 4 px の帯
            foreach (var band in g.Bands)
            {
                var y0 = Y(Math.Min(Math.Max(band.From, band.To), g.Max));
                var y1 = Y(Math.Max(Math.Min(band.From, band.To), g.Min));
                if (y1 - y0 > 0.5)
                {
                    dc.DrawRectangle(Res(band.Danger ? "Brush.Danger" : "Brush.Warn"), null, new Rect(P(64, y0), P(68, y1)));
                }
            }

            var ink = Res("Brush.Tape.Ink");
            var tick = MakePen(ink, LinePx(1.2));
            var numberSize = Num("Type.Caption", 12);
            foreach (var t in Steps(lo, hi, g.MinorStep).Concat(Steps(lo, hi, g.MajorStep)).Distinct())
            {
                var major = IsMultiple(t, g.MajorStep);
                var y = Math.Round(Y(t) * s) / s + 0.5 / s;
                dc.DrawLine(tick, P(BodyWidth - (major ? 12 : 6), y), P(BodyWidth, y));
                if (!major)
                {
                    continue;
                }
                var label = Text(TickText(t), "Font.Mono", numberSize, ink);
                var h = label.Height / s;
                if (IsLabelHidden(Y(t) - h / 2, Y(t) + h / 2))
                {
                    continue;
                }
                var at = P(62, Y(t));
                dc.DrawText(label, new Point(at.X - label.WidthIncludingTrailingWhitespace, at.Y - label.Height / 2));
            }
        }
        dc.Pop();
        dc.DrawRectangle(null, MakePen(Res("Brush.Tape.Stroke"), strokePx), Inset(body, strokePx / 2));

        // 中央の枠と現在値(18 px・等幅・BrushKey の色)、右に三角形
        var box = new Rect(P(BoxX, BoxY), P(BoxX + BoxW, BoxY + BoxH));
        var boxPen = LinePx(1.5);
        dc.DrawRectangle(Res("Brush.Tape.Box"), MakePen(color, boxPen), Inset(box, boxPen / 2));
        var valueSize = FontPx(18);
        var value = Text(ShownText, "Font.Mono", valueSize, color);
        while (value.WidthIncludingTrailingWhitespace > box.Width - 6 && valueSize > Num("Type.Small", 11))
        {
            valueSize -= 1;
            value = Text(ShownText, "Font.Mono", valueSize, color);
        }
        dc.DrawText(value, new Point(box.X + (box.Width - value.WidthIncludingTrailingWhitespace) / 2, box.Y + (box.Height - value.Height) / 2));

        var tri = new StreamGeometry();
        using (var c = tri.Open())
        {
            c.BeginFigure(P(66, center - 8), true, true);
            c.PolyLineTo([P(76, center), P(66, center + 8)], true, true);
        }
        tri.Freeze();
        dc.DrawGeometry(color, null, tri);

        // 変化の向き(x = 88、太さ 2)。上下の端で止める
        if (HasShownValue)
        {
            var length = TrendLength(_recent, px);
            if (length != 0)
            {
                var end = Math.Clamp(center - length, 0, BodyHeight);
                dc.DrawLine(MakePen(Res("Brush.Tape.Trend"), LinePx(2)), P(88, center), P(88, end));
            }
        }
    }

    private static Rect Inset(Rect r, double d) => new(r.X + d, r.Y + d, Math.Max(0, r.Width - d * 2), Math.Max(0, r.Height - d * 2));
}
