// 大きい数字(画面設計書 5.1)。上にラベル、下に値と単位(値の 40%・間 4 px)。
// スキンの数字の枠(管 / 角括弧)と、数字の光り(同じ形の 4 px の輪郭を Temp の色で下に描く)を付ける。
using System.Windows;
using System.Windows.Media;
using RigSight.App.Themes;

namespace RigSight.App.Controls;

public class BigNumber : ValuePart
{
    private const double LabelGap = 4;
    private const double UnitGap = 4;
    private const double GlowPen = 4;

    private Layout? _layout;

    private sealed record Layout(
        FormattedText? Label, Geometry Number, double NumberWidth, FormattedText? Unit,
        double RowTop, double RowHeight, double Baseline, double NumberBaseline,
        NumberFrameKind Frame, double PadX, double PadY, Size Size);

    protected override Size MeasureOverride(Size availableSize)
    {
        _layout = BuildLayout();
        return _layout.Size;
    }

    protected override void OnPartPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPartPropertyChanged(e);
        _layout = null;
    }

    protected override void OnSkinChanged()
    {
        _layout = null;
        base.OnSkinChanged();
    }

    private Layout BuildLayout()
    {
        var label = string.IsNullOrEmpty(Label) ? null : Text(Label, "Font.Body", Num("Type.Caption", 12), Res("Brush.Sub"));
        var size = Large ? Num("Type.Display", 44) : Num("Type.Big", 32);
        var typeface = NumberTypeface();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var (shape, width, numberBaseline) = NumberShape.Build(ShownText, typeface, size, dpi);
        var unit = string.IsNullOrEmpty(Unit) ? null : Text(Unit, typeface, Math.Max(size * 0.4, Num("Type.Small", 11)), Res("Brush.Sub"));

        var frame = TryFindResource("Skin.NumberFrame") is NumberFrameKind f ? f : NumberFrameKind.None;
        // 画面設計書 4.3: 管は内側 縦 2・横 14 と枠 1 px、角括弧は横 10 と線 2 px
        var (padX, padY) = frame switch
        {
            NumberFrameKind.Tube => (14.0 + 1, 2.0 + 1),
            NumberFrameKind.Bracket => (10.0 + 2, 0.0),
            _ => (0.0, 0.0),
        };

        // 行の高さは文字の大きさの 1.05 倍(4.2 の 44 → 46、32 → 34)。数字の見える高さを行の中央に置く
        var rowHeight = Math.Round(size * 1.05);
        var cap = NumberShape.CapHeight(typeface, size);
        var rowTop = (label?.Height ?? -LabelGap) + LabelGap + padY;
        var baseline = rowTop + (rowHeight + cap) / 2;

        var contentWidth = width + (unit is null ? 0 : UnitGap + unit.WidthIncludingTrailingWhitespace);
        var total = new Size(
            Math.Ceiling(Math.Max(label?.WidthIncludingTrailingWhitespace ?? 0, contentWidth + padX * 2)),
            Math.Ceiling(rowTop + rowHeight + padY));
        return new Layout(label, shape, width, unit, rowTop, rowHeight, baseline, numberBaseline, frame, padX, padY, total);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var l = _layout ??= BuildLayout();
        if (l.Label is not null)
        {
            dc.DrawText(l.Label, new Point(0, 0));
        }

        var contentWidth = l.NumberWidth + (l.Unit is null ? 0 : UnitGap + l.Unit.WidthIncludingTrailingWhitespace);
        var frameRect = new Rect(0, l.RowTop - l.PadY, contentWidth + l.PadX * 2, l.RowHeight + l.PadY * 2);
        DrawFrame(dc, l.Frame, frameRect);

        var x = l.PadX;
        dc.PushTransform(new TranslateTransform(x, l.Baseline - l.NumberBaseline));
        var glow = Num("Skin.NumberGlow", 0);
        if (glow > 0 && HasDigits(ShownText))
        {
            var pen = new Pen(WithOpacity(Res("Brush.Temp"), glow), GlowPen) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, l.Number);
        }
        dc.DrawGeometry(Res(BrushKey), null, l.Number);
        dc.Pop();

        if (l.Unit is not null)
        {
            dc.DrawText(l.Unit, new Point(x + l.NumberWidth + UnitGap, l.Baseline - l.Unit.Baseline));
        }
    }

    private static bool HasDigits(string s) => s.Any(char.IsDigit);

    private void DrawFrame(DrawingContext dc, NumberFrameKind frame, Rect r)
    {
        switch (frame)
        {
            case NumberFrameKind.Tube:
            {
                // 角丸 20、地は Nixie.FrameBg(不透明度 0.85 込み)、枠 1 px
                var inner = new Rect(r.X + 0.5, r.Y + 0.5, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1));
                var radius = Math.Min(20, inner.Height / 2);
                dc.DrawRoundedRectangle(Res("Brush.Nixie.FrameBg"), MakePen(Res("Brush.Nixie.FrameStroke"), LinePx(1)), inner, radius, radius);
                break;
            }
            case NumberFrameKind.Bracket:
            {
                // 左右だけの 2 px の角括弧(Accent)。上下の線は引かない
                var pen = MakePen(Res("Brush.Accent"), 2, PenLineCap.Square);
                const double arm = 6;
                var top = r.Top + 1;
                var bottom = r.Bottom - 1;
                var left = r.Left + 1;
                var right = r.Right - 1;
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(left + arm, top), false, false);
                    c.PolyLineTo([new Point(left, top), new Point(left, bottom), new Point(left + arm, bottom)], true, true);
                    c.BeginFigure(new Point(right - arm, top), false, false);
                    c.PolyLineTo([new Point(right, top), new Point(right, bottom), new Point(right - arm, bottom)], true, true);
                }
                g.Freeze();
                dc.DrawGeometry(null, pen, g);
                break;
            }
        }
    }
}
