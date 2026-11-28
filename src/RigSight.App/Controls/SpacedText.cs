// 見出しの文字。スキンの Skin.SpacedHeadings が true のときは、英字の続きの中だけ字間を 0.12em 広げて描く(日本語には効かせない。画面設計書 4.1)。
// 幅が足りなければ末尾を「…」で切る。スキンが変わったら測り直す。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Media;
using RigSight.App.Themes;

namespace RigSight.App.Controls;

public class SpacedText : FrameworkElement
{
    /// <summary>英字の字間(文字の大きさに掛ける)。</summary>
    public const double LetterSpacing = 0.12;

    private const string Ellipsis = "…";
    private const FrameworkPropertyMetadataOptions Remeasure =
        FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(SpacedText),
        new FrameworkPropertyMetadata("", Remeasure, (d, e) => AutomationProperties.SetName(d, (string?)e.NewValue ?? "")));
    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(
        typeof(SpacedText), new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, Remeasure | FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(SpacedText), new FrameworkPropertyMetadata(SystemFonts.MessageFontSize, Remeasure | FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(
        typeof(SpacedText), new FrameworkPropertyMetadata(FontWeights.Normal, Remeasure | FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(SpacedText), new FrameworkPropertyMetadata(SystemColors.ControlTextBrush, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    public SpacedText()
    {
        Focusable = false;
        SnapsToDevicePixels = true;
        Loaded += (_, _) => SkinManager.Changed += InvalidateMeasure;
        Unloaded += (_, _) => SkinManager.Changed -= InvalidateMeasure;
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    /// <summary>英字(ASCII の1文字)か。日本語・絵文字などは false。</summary>
    public static bool IsLatin(string element) => element.Length == 1 && char.IsAscii(element[0]);

    /// <summary>描く単位(1文字ずつ)と、その後ろに字間を足すか。字間は英字の続きの中だけ(英字と次の英字の間)。</summary>
    public static IReadOnlyList<(string Element, bool SpaceAfter)> Plan(string text)
    {
        var elements = Elements(text);
        return [.. elements.Select((e, i) => (e, i + 1 < elements.Count && IsLatin(e) && IsLatin(elements[i + 1])))];
    }

    private static List<string> Elements(string text)
    {
        var list = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(text ?? "");
        while (e.MoveNext())
        {
            list.Add(e.GetTextElement());
        }
        return list;
    }

    private bool Spaced => TryFindResource("Skin.SpacedHeadings") is true;

    private FormattedText Format(string text, Brush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal), FontSize, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>置く文字と位置。幅が足りなければ末尾を「…」に替える。</summary>
    private (List<(FormattedText Text, double X)> Items, Size Size) Layout(double maxWidth, Brush brush)
    {
        var items = new List<(FormattedText, double)>();
        var height = Format("Ag", brush).Height;
        var text = Text ?? "";
        if (!Spaced)
        {
            var ft = Format(text, brush);
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
            // 測った幅は画素に丸められて少し縮むことがある(拡大率 125% など)。字間ありと同じく 0.5 の余裕を見て、入る題を切らない
            if (double.IsFinite(maxWidth) && maxWidth > 0 && ft.WidthIncludingTrailingWhitespace > maxWidth + 0.5)
            {
                ft.MaxTextWidth = maxWidth;
            }
            items.Add((ft, 0));
            return (items, new Size(Math.Ceiling(Math.Min(ft.WidthIncludingTrailingWhitespace, double.IsFinite(maxWidth) ? maxWidth : double.MaxValue)), Math.Ceiling(Math.Max(height, ft.Height))));
        }

        var gap = FontSize * LetterSpacing;
        double x = 0, end = 0;
        foreach (var (element, spaceAfter) in Plan(text))
        {
            var ft = Format(element, brush);
            items.Add((ft, x));
            end = x + ft.WidthIncludingTrailingWhitespace;
            x = end + (spaceAfter ? gap : 0);
        }
        if (double.IsFinite(maxWidth) && end > maxWidth + 0.5)
        {
            var ellipsis = Format(Ellipsis, brush);
            var keep = KeepBeforeEllipsis([.. items.Select(i => (i.Item2, i.Item1.WidthIncludingTrailingWhitespace))], ellipsis.WidthIncludingTrailingWhitespace, maxWidth);
            items.RemoveRange(keep, items.Count - keep);
            var at = items.Count == 0 ? 0 : items[^1].Item2 + items[^1].Item1.WidthIncludingTrailingWhitespace;
            items.Add((ellipsis, at));
            end = Math.Min(maxWidth, at + ellipsis.WidthIncludingTrailingWhitespace);
        }
        return (items, new Size(Math.Ceiling(end), Math.Ceiling(height)));
    }

    /// <summary>「…」の前に残せる字の数。残した最後の字の終わりに「…」を足しても maxWidth を越えない所まで。</summary>
    internal static int KeepBeforeEllipsis(IReadOnlyList<(double X, double Width)> items, double ellipsisWidth, double maxWidth)
    {
        var keep = items.Count;
        while (keep > 0 && items[keep - 1].X + items[keep - 1].Width + ellipsisWidth > maxWidth)
        {
            keep--;
        }
        return keep;
    }

    protected override Size MeasureOverride(Size availableSize) => Layout(availableSize.Width, Foreground).Size;

    protected override void OnRender(DrawingContext dc)
    {
        foreach (var (text, x) in Layout(RenderSize.Width, Foreground).Items)
        {
            dc.DrawText(text, new Point(x, 0));
        }
    }
}
