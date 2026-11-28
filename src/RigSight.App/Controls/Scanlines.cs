// 走査線(レトロ端末。画面設計書 4.3)。縦 3 px ごとに 1 px の Brush.Shade(不透明度 0.28)を繰り返して重ねる。
// Skin.Scanlines が true の時だけ描く。マウスを受けない。地(Bg)やカードの上に、重ねたい範囲いっぱいに置く。
using System.Windows;
using System.Windows.Media;
using RigSight.App.Themes;

namespace RigSight.App.Controls;

public class Scanlines : FrameworkElement
{
    private const double Period = 3, LineHeight = 1, Opacity0 = 0.28;

    public Scanlines()
    {
        Focusable = false;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        Loaded += (_, _) => SkinManager.Changed += InvalidateVisual;
        Unloaded += (_, _) => SkinManager.Changed -= InvalidateVisual;
    }

    protected override Size MeasureOverride(Size availableSize) => default;

    protected override void OnRender(DrawingContext dc)
    {
        if (TryFindResource("Skin.Scanlines") is not true || TryFindResource("Brush.Shade") is not Brush shade
            || TryFindResource("Brush.Transparent") is not Brush clear)
        {
            return;
        }
        var line = shade.Clone();
        line.Opacity = Opacity0;
        line.Freeze();
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(clear, null, new RectangleGeometry(new Rect(0, 0, 4, Period))));
        tile.Children.Add(new GeometryDrawing(line, null, new RectangleGeometry(new Rect(0, 0, 4, LineHeight))));
        tile.Freeze();
        var brush = new DrawingBrush(tile)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
            Viewport = new Rect(0, 0, 4, Period),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 4, Period),
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        dc.DrawRectangle(brush, null, new Rect(RenderSize));
    }
}
