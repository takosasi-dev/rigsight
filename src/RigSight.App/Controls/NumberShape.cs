// 数字の文字列を形(Geometry)にする。数字は同じ幅の枠に置いて、毎秒変わっても桁が揺れないようにする(Tabular の代わり)。
// 形にすると、同じ形で光り(太い輪郭)と本体を重ねて描ける。
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace RigSight.App.Controls;

internal static class NumberShape
{
    /// <summary>文字列の形を作る。原点は文字の行の左上。Width は送り幅の合計、Baseline は行の上端からの基準線。</summary>
    public static (Geometry Shape, double Width, double Baseline) Build(string text, Typeface typeface, double size, double pixelsPerDip)
    {
        FormattedText Glyph(string s) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, Ink, pixelsPerDip);

        double cell = 0;
        for (var c = '0'; c <= '9'; c++)
        {
            cell = Math.Max(cell, Glyph(new string(c, 1)).WidthIncludingTrailingWhitespace);
        }

        var group = new GeometryGroup();
        double x = 0, baseline = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var s = rune.ToString();
            var ft = Glyph(s);
            baseline = Math.Max(baseline, ft.Baseline);
            var advance = ft.WidthIncludingTrailingWhitespace;
            var width = Rune.IsDigit(rune) ? cell : advance;
            group.Children.Add(ft.BuildGeometry(new Point(x + (width - advance) / 2, 0)));
            x += width;
        }
        if (text.Length == 0)
        {
            baseline = Glyph("0").Baseline;
        }
        group.Freeze();
        return (group, x, baseline);
    }

    /// <summary>書体の大文字の高さ(数字の見える高さの目安)。読めなければ大きさの 0.7。</summary>
    public static double CapHeight(Typeface typeface, double size) =>
        typeface.TryGetGlyphTypeface(out var g) ? g.CapsHeight * size : size * 0.7;

    /// <summary>形を作るだけなので色は要らない(透明の単色)。</summary>
    private static readonly Brush Ink = MakeInk();

    private static SolidColorBrush MakeInk()
    {
        var b = new SolidColorBrush();
        b.Freeze();
        return b;
    }
}
