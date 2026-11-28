// 履歴の散布図(FR-92・画面設計書 7.4)。WPF の描画だけで、点は半径 2・Temp の色、古い点ほど薄く(最新 1.0 → 最古 0.15)描く。
// 不透明度は 16 段に分け、段ごとに凍らせたブラシを1つ作って、古い順に重ねる。軸は上下・左右の端の値と、軸の名前を出す。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using RigSight.App.Themes;
using RigSight.Core.Log;

namespace RigSight.App.Pages.History;

public sealed class ScatterChart : FrameworkElement
{
    private const int OpacitySteps = 16;
    private const double Radius = 2;

    private IReadOnlyList<ScatterPoint> _points = [];
    private string _xTitle = "";
    private string _yTitle = "";
    private (double Min, double Max)? _xFixed;
    private (double Min, double Max)? _yFixed;
    private Func<double, string> _xFormat = v => v.ToString("0.#", CultureInfo.InvariantCulture);
    private Func<double, string> _yFormat = v => v.ToString("0.#", CultureInfo.InvariantCulture);

    public ScatterChart()
    {
        ClipToBounds = true;
        Focusable = false;
        Loaded += (_, _) => SkinManager.Changed += InvalidateVisual;
        Unloaded += (_, _) => SkinManager.Changed -= InvalidateVisual;
    }

    /// <summary>点は時刻の古い順の前提(読み込みの順)。範囲を決め打ちにする軸(% など)は fixed に渡す。</summary>
    public void SetData(IReadOnlyList<ScatterPoint> points, string xTitle, string yTitle,
        Func<double, string> xFormat, Func<double, string> yFormat,
        (double Min, double Max)? xFixed = null, (double Min, double Max)? yFixed = null)
    {
        _points = points;
        (_xTitle, _yTitle, _xFormat, _yFormat, _xFixed, _yFixed) = (xTitle, yTitle, xFormat, yFormat, xFixed, yFixed);
        AutomationProperties.SetName(this, $"散布図 {xTitle} と {yTitle}、{points.Count.ToString(CultureInfo.InvariantCulture)} 点");
        InvalidateVisual();
    }

    private Brush Res(string key) => TryFindResource(key) as Brush ?? TryFindResource("Brush.Text") as Brush ?? SystemColors.WindowTextBrush;
    private double Num(string key, double fallback) => TryFindResource(key) is double d ? d : fallback;

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 40 || h < 40)
        {
            return;
        }
        dc.DrawRectangle(Res("Brush.Transparent"), null, new Rect(0, 0, w, h));

        var small = Num("Type.Small", 11);
        var sub = Res("Brush.Sub");
        var typeface = new Typeface(TryFindResource("Font.Body") as FontFamily ?? SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Text(string s) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, small, sub, dpi);

        var xr = Range(p => p.X, _xFixed);
        var yr = Range(p => p.Y, _yFixed);
        var yTop = Text(_yFormat(yr.Max));
        var yBottom = Text(_yFormat(yr.Min));
        var yTitle = Text(_yTitle);
        var xLeft = Text(_xFormat(xr.Min));
        var xRight = Text(_xFormat(xr.Max));
        var xTitle = Text(_xTitle);

        // 左に Y の端の値、上に Y の名前、下に X の端の値と X の名前
        var left = Math.Max(yTop.Width, yBottom.Width) + 8;
        var top = yTitle.Height + 6;
        var bottom = xLeft.Height + 4;
        var plot = new Rect(left, top, Math.Max(1, w - left - 8), Math.Max(1, h - top - bottom - 4));

        var gridThickness = Num("Line.Thin", 1);
        var gridPen = new Pen(Res("Brush.Grid"), gridThickness);
        gridPen.Freeze();
        foreach (var f in new[] { 0.0, 0.5, 1.0 })
        {
            var y = Math.Round(plot.Top + plot.Height * f) + 0.5;
            dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            var x = Math.Round(plot.Left + plot.Width * f) + 0.5;
            dc.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
        dc.DrawText(yTitle, new Point(plot.Left, 0));
        dc.DrawText(yTop, new Point(left - 6 - yTop.Width, plot.Top - yTop.Height / 2));
        dc.DrawText(yBottom, new Point(left - 6 - yBottom.Width, plot.Bottom - yBottom.Height / 2));
        var labelY = plot.Bottom + 4;
        dc.DrawText(xLeft, new Point(plot.Left, labelY));
        dc.DrawText(xRight, new Point(plot.Right - xRight.Width, labelY));
        dc.DrawText(xTitle, new Point(plot.Left + (plot.Width - xTitle.Width) / 2, labelY));

        if (_points.Count == 0)
        {
            return;
        }
        var oldest = _points[0].UtcAt.Ticks;
        var span = Math.Max(1, _points[^1].UtcAt.Ticks - oldest);
        var baseBrush = Res("Brush.Temp");
        var brushes = new Brush[OpacitySteps];
        for (var i = 0; i < OpacitySteps; i++)
        {
            var b = baseBrush.Clone();
            b.Opacity = 0.15 + 0.85 * i / (OpacitySteps - 1);
            b.Freeze();
            brushes[i] = b;
        }
        dc.PushClip(new RectangleGeometry(new Rect(plot.Left - Radius, plot.Top - Radius, plot.Width + Radius * 2, plot.Height + Radius * 2)));
        foreach (var p in _points)
        {
            var step = (int)Math.Round((p.UtcAt.Ticks - oldest) / (double)span * (OpacitySteps - 1));
            var x = plot.Left + (Math.Clamp(p.X, xr.Min, xr.Max) - xr.Min) / (xr.Max - xr.Min) * plot.Width;
            var y = plot.Bottom - (Math.Clamp(p.Y, yr.Min, yr.Max) - yr.Min) / (yr.Max - yr.Min) * plot.Height;
            dc.DrawEllipse(brushes[Math.Clamp(step, 0, OpacitySteps - 1)], null, new Point(x, y), Radius, Radius);
        }
        dc.Pop();
    }

    /// <summary>決め打ちが無ければ、値の範囲に 5% の余白を足す。点が無い・幅が 0 のときも割り算できる幅にする。</summary>
    private (double Min, double Max) Range(Func<ScatterPoint, double> pick, (double Min, double Max)? fixedRange)
    {
        if (fixedRange is { } f)
        {
            return f;
        }
        if (_points.Count == 0)
        {
            return (0, 1);
        }
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        foreach (var p in _points)
        {
            var v = pick(p);
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }
        var pad = Math.Max((max - min) * 0.05, Math.Max(Math.Abs(max) * 0.01, 0.5));
        var lo = min >= 0 && min - pad < 0 ? 0 : min - pad;
        return (lo, max + pad);
    }
}
