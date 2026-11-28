// 内側の影(計器盤・航空計器。画面設計書 5.6)。上辺に 1 px の明るい線(白 0.05)、下辺に高さ 6 の暗い帯(黒 0 → 0.45)。
// Skin.InnerShadow が true の時だけ描く。いちばん近い祖先の Border(カード)の内側いっぱいに描くので、カードの中身の Grid の最初の子に置けばよい。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RigSight.App.Themes;

namespace RigSight.App.Controls;

public class InnerShadow : FrameworkElement
{
    private const double BandHeight = 6;

    public InnerShadow()
    {
        Focusable = false;
        IsHitTestVisible = false;
        Loaded += (_, _) => SkinManager.Changed += InvalidateVisual;
        Unloaded += (_, _) => SkinManager.Changed -= InvalidateVisual;
        // 自分の描画は祖先の Border の配置が決まる前に走るので、配置が終わった後に範囲を測り直し、変わっていれば描き直す
        LayoutUpdated += (_, _) =>
        {
            var area = MeasureArea();
            if (area != _area)
            {
                _area = area;
                InvalidateVisual();
            }
        };
    }

    private (Rect Rect, double Radius)? _area;

    protected override Size MeasureOverride(Size availableSize) => default;

    private Border? HostBorder()
    {
        for (var v = VisualTreeHelper.GetParent(this); v is not null; v = VisualTreeHelper.GetParent(v))
        {
            if (v is Border b)
            {
                return b;
            }
        }
        return null;
    }

    /// <summary>描く範囲(自分の座標)と角丸。祖先の Border の内側。Border が無ければ自分の範囲。</summary>
    private (Rect, double)? MeasureArea()
    {
        if (HostBorder() is { } border)
        {
            if (border.ActualWidth <= 0 || !border.IsAncestorOf(this))
            {
                return null;
            }
            var t = border.BorderThickness;
            var inner = new Rect(t.Left, t.Top, Math.Max(0, border.ActualWidth - t.Left - t.Right), Math.Max(0, border.ActualHeight - t.Top - t.Bottom));
            return (border.TransformToDescendant(this).TransformBounds(inner), Math.Max(0, border.CornerRadius.TopLeft - t.Left));
        }
        return (new Rect(RenderSize), TryFindResource("Radius.CardValue") is double r ? r : 0);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (TryFindResource("Skin.InnerShadow") is not true)
        {
            return;
        }
        if (_area is not var (area, radius) || area.Width < 1 || area.Height < BandHeight * 2)
        {
            return;
        }

        dc.PushClip(new RectangleGeometry(area, radius, radius));
        if (TryFindResource("Brush.Shine") is Brush shine)
        {
            var line = shine.Clone();
            line.Opacity = 0.05;
            line.Freeze();
            dc.DrawRectangle(line, null, new Rect(area.X, area.Y, area.Width, 1));
        }
        if (TryFindResource("Color.Shade") is Color shade)
        {
            var band = new LinearGradientBrush(
                Color.FromArgb(0, shade.R, shade.G, shade.B),
                Color.FromArgb((byte)Math.Round(255 * 0.45), shade.R, shade.G, shade.B),
                new Point(0, 0), new Point(0, 1));
            band.Freeze();
            dc.DrawRectangle(band, null, new Rect(area.X, area.Bottom - BandHeight, area.Width, BandHeight));
        }
        dc.Pop();
    }
}
