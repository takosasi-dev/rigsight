// トレイのアイコンの絵(画面設計書 8.3): 角丸 4 の四角に値の整数を描き、アイコンのハンドルにする。
// 値 → 文字・桁 → 文字の大きさ・DPI → 寸法は、窓もハンドルも要らない純粋な関数(TrayIconText)に分ける。
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RigSight.App.Tray;

internal static class TrayIconText
{
    public const string OutOfRange = "--";
    private static readonly int[] Sizes = [16, 20, 24, 32];

    /// <summary>値の整数(四捨五入)。値なし・0〜999 の外は「--」(FR-34)。</summary>
    internal static string Compose(double? value)
    {
        if (value is not { } v || !double.IsFinite(v))
        {
            return OutOfRange;
        }
        var rounded = Math.Round(v, MidpointRounding.AwayFromZero);
        return rounded is < 0 or > 999 ? OutOfRange : ((int)rounded).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>文字の大きさ(px)。3 桁は 1 段小さくする。</summary>
    internal static double FontPx(int iconPx, string text) => iconPx * (text.Length >= 3 ? 0.56 : 0.72);

    /// <summary>システムの小さいアイコンの寸法(物理 px)を 16 / 20 / 24 / 32 に寄せる。</summary>
    internal static int IconPx(int systemSmallIconPx) => Sizes.FirstOrDefault(s => systemSmallIconPx <= s, Sizes[^1]);

    /// <summary>角丸の半径(16 px のとき 4)。</summary>
    internal static double RadiusPx(int iconPx) => 4.0 * iconPx / 16;
}

internal static class TrayIconRenderer
{
    /// <summary>絵を描いてアイコンのハンドルを作る。呼び側が使い終わったら DestroyIcon で消す。</summary>
    public static nint Render(string text, int px, Brush background, Brush ink, FontFamily font)
    {
        var visual = new DrawingVisual();
        TextOptions.SetTextFormattingMode(visual, TextFormattingMode.Display);
        using (var dc = visual.RenderOpen())
        {
            var r = TrayIconText.RadiusPx(px);
            dc.DrawRoundedRectangle(background, null, new Rect(0, 0, px, px), r, r);
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), TrayIconText.FontPx(px, text), ink, 1.0);
            dc.DrawText(formatted, new Point((px - formatted.Width) / 2, (px - formatted.Height) / 2));
        }
        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        using var gdi = new System.Drawing.Bitmap(stream);
        return gdi.GetHicon();
    }
}
