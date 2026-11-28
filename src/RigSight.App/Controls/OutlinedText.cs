// 文字の輪郭を描く文字(オーバーレイの縁取り FR-76・数字の光り)。影の効果の代わりに、同じ文字の形を太い線で下に描く。
// 輪郭は文字の外へ OutlineThickness だけ出る(線の太さはその 2 倍)。色を指定しなければ文字は Brush.Text、輪郭は Brush.Shade。
using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using RigSight.App.Themes;

namespace RigSight.App.Controls;

public class OutlinedText : FrameworkElement
{
    private const FrameworkPropertyMetadataOptions Redraw =
        FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(OutlinedText), new FrameworkPropertyMetadata("", Redraw));
    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(
        typeof(OutlinedText), new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, Redraw | FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(OutlinedText), new FrameworkPropertyMetadata(SystemFonts.MessageFontSize, Redraw | FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(
        typeof(OutlinedText), new FrameworkPropertyMetadata(FontWeights.Normal, Redraw | FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(OutlinedText), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty OutlineProperty = DependencyProperty.Register(
        nameof(Outline), typeof(Brush), typeof(OutlinedText), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty OutlineThicknessProperty = DependencyProperty.Register(
        nameof(OutlineThickness), typeof(double), typeof(OutlinedText), new FrameworkPropertyMetadata(1.0, Redraw));
    public static readonly DependencyProperty OutlineOpacityProperty = DependencyProperty.Register(
        nameof(OutlineOpacity), typeof(double), typeof(OutlinedText), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public OutlinedText()
    {
        Focusable = false;
        Loaded += (_, _) => SkinManager.Changed += InvalidateVisual;
        Unloaded += (_, _) => SkinManager.Changed -= InvalidateVisual;
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Outline { get => (Brush?)GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }
    /// <summary>文字の外へ出る輪郭の幅(px)。0 なら輪郭なし。</summary>
    public double OutlineThickness { get => (double)GetValue(OutlineThicknessProperty); set => SetValue(OutlineThicknessProperty, value); }
    public double OutlineOpacity { get => (double)GetValue(OutlineOpacityProperty); set => SetValue(OutlineOpacityProperty, value); }

    private double Pad => Math.Max(0, OutlineThickness);

    private FormattedText Format(Brush brush) =>
        new(Text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal), FontSize, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private Brush Token(string key) => TryFindResource(key) as Brush ?? SystemColors.WindowTextBrush;

    protected override Size MeasureOverride(Size availableSize)
    {
        var ft = Format(Token("Brush.Text"));
        return new Size(Math.Ceiling(ft.WidthIncludingTrailingWhitespace + Pad * 2), Math.Ceiling(ft.Height + Pad * 2));
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Text))
        {
            return;
        }
        var fill = Fill ?? Token("Brush.Text");
        var geometry = Format(fill).BuildGeometry(new Point(Pad, Pad));
        if (Pad > 0 && OutlineOpacity > 0)
        {
            var outline = Outline ?? Token("Brush.Shade");
            if (OutlineOpacity < 1)
            {
                outline = outline.Clone();
                outline.Opacity = OutlineOpacity;
                outline.Freeze();
            }
            var pen = new Pen(outline, Pad * 2) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }
        dc.DrawGeometry(fill, null, geometry);
    }
}
