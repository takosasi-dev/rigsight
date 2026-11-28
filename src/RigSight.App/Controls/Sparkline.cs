// 小さい折れ線(画面設計書 5.6。小窓 100 x 24、オーバーレイ 60 x 16)。目盛り無し・線 1.5。NaN の所で線を切る。
// 縦の範囲は渡された値の最小と最大。色はトークン名で受け取り、スキンが変わると描き直す。
using System.Windows;
using System.Windows.Media;
using RigSight.App.Themes;

namespace RigSight.App.Controls;

public class Sparkline : FrameworkElement
{
    private IReadOnlyList<double> _values = [];
    private string _brushKey = "Brush.Temp";

    public Sparkline()
    {
        Focusable = false;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        Loaded += (_, _) => SkinManager.Changed += InvalidateVisual;
        Unloaded += (_, _) => SkinManager.Changed -= InvalidateVisual;
    }

    /// <summary>値(古い順)と線の色のトークン名。NaN は切れ目。</summary>
    public void SetData(IReadOnlyList<double> values, string brushKey)
    {
        _values = values;
        _brushKey = brushKey;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(100, 24);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        var thickness = TryFindResource("Line.Series") is double t ? t : 1.5;
        var finite = _values.Where(double.IsFinite).ToList();
        if (w < 4 || h < 4 || finite.Count == 0)
        {
            return;
        }
        var min = finite.Min();
        var max = finite.Max();
        var pad = thickness;
        double Y(double v) => max - min < 1e-9 ? h / 2 : pad + (max - v) / (max - min) * (h - pad * 2);
        var step = _values.Count > 1 ? w / (_values.Count - 1) : 0;

        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            var open = false;
            for (var i = 0; i < _values.Count; i++)
            {
                var v = _values[i];
                if (!double.IsFinite(v))
                {
                    open = false;
                    continue;
                }
                var p = new Point(i * step, Y(v));
                if (!open)
                {
                    c.BeginFigure(p, false, false);
                    // 1点だけの区間でも見えるように、短い横線から始める
                    c.LineTo(new Point(p.X + Math.Min(1, Math.Max(step, 1)), p.Y), true, true);
                    open = true;
                }
                else
                {
                    c.LineTo(p, true, true);
                }
            }
        }
        g.Freeze();
        var brush = TryFindResource(_brushKey) as Brush ?? TryFindResource("Brush.Text") as Brush ?? SystemColors.WindowTextBrush;
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        dc.DrawGeometry(null, pen, g);
        dc.Pop();
    }
}
