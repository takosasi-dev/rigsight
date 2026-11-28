// 折れ線のグラフ(画面設計書 5.4)。WPF の描画だけで描く。値が NaN の点で線を切り、点が多いときは画素ごとに間引く。
// 色・線の太さはスキンのトークンから取り、スキンが変わると描き直す。マウスを重ねると時刻と各系列の値を出す。
// 下に時刻の軸を出し、EnableRangeSelect なら横にドラッグして範囲を選べる(RangeSelected)。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using RigSight.App.Themes;

namespace RigSight.App.Controls;

/// <summary>グラフの1本。Times と Values は同じ長さで、時刻の昇順。NaN は切れ目。</summary>
public sealed class ChartSeries
{
    public required string Name { get; init; }
    public string Unit { get; init; } = "";
    public required DateTime[] Times { get; init; }
    public required double[] Values { get; init; }
    /// <summary>スキンのブラシのトークン名(Brush.Temp など)。スキンが変わると色も変わる。</summary>
    public required string BrushKey { get; init; }
    /// <summary>線の太さのトークン名(Line.Temp など)。</summary>
    public string ThicknessKey { get; init; } = "Line.Series";
    public double[]? Dash { get; init; }
    /// <summary>0 は左の軸、1 は右の軸。</summary>
    public int Axis { get; init; }
    /// <summary>軸の範囲を決め打ちにする(使用率の 0〜100 など)。null なら値から決める。</summary>
    public (double Min, double Max)? Range { get; init; }
    /// <summary>スキンの「線の光り」「線の下の面」を付ける(温度の線)。</summary>
    public bool Emphasis { get; init; }
    public Func<double, string> Format { get; init; } = v => v.ToString("0.#", CultureInfo.InvariantCulture);
}

/// <summary>履歴のグラフの目印(縦の破線と上端のラベル)。</summary>
public sealed record ChartMarker(DateTime At, string Label, string BrushKey);

/// <summary>時刻の軸の刻みと書式、ドラッグの位置と時刻の換算(描画に依らない計算だけ)。</summary>
internal static class TimeAxis
{
    /// <summary>この高さより低いグラフには時刻の軸を出さない(詳細の推移の小さいグラフなど)。</summary>
    public const double MinHeight = 100;

    /// <summary>これより短いドラッグは範囲の選択にしない(クリックの手ぶれ)。</summary>
    public const double MinDragPixels = 6;

    private static readonly TimeSpan[] Steps =
    [
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(3), TimeSpan.FromHours(6), TimeSpan.FromHours(12),
        TimeSpan.FromDays(1), TimeSpan.FromDays(2),
    ];

    /// <summary>範囲の長さで決める書式: 10 分以下は秒まで、24 時間以下は分まで、それより長いと日付も。</summary>
    public static string FormatFor(TimeSpan span) =>
        span <= TimeSpan.FromMinutes(10) ? "HH:mm:ss" : span <= TimeSpan.FromHours(24) ? "HH:mm" : "M/d HH:mm";

    /// <summary>両端のほかに置ける刻みの数(0〜3)。ラベルの間を 24 px 以上空ける。</summary>
    public static int MaxInterior(double plotWidth, double labelWidth) =>
        Math.Clamp((int)Math.Floor(plotWidth / (labelWidth + 24)) - 2, 0, 3);

    /// <summary>
    /// 両端の間に置く刻み(UTC)。ローカル時刻のきりのよい時刻(15 分ごと・0 時など)で、1〜maxInterior 個。
    /// 両端から minGap より近い刻みは、端のラベルと重なるので置かない。置けなければ空。
    /// </summary>
    public static IReadOnlyList<DateTime> Ticks(DateTime fromUtc, DateTime toUtc, int maxInterior, TimeSpan minGap)
    {
        if (maxInterior <= 0 || toUtc <= fromUtc)
        {
            return [];
        }
        var fromLocal = fromUtc.ToLocalTime().Ticks;
        var toLocal = toUtc.ToLocalTime().Ticks;
        // 端の近くを除いた所に均等に並ぶ間隔や、全体を max + 1.5 に分けた間隔より細かい刻みは使わない(真ん中に寄り集まらないように)
        // ponytail: 見た目で決めた目安。刻みが偏って見える範囲が出たら、候補ごとに間隔のばらつきを比べる形にする
        var span = toUtc - fromUtc;
        var minStep = Math.Max((span - minGap - minGap).Ticks / (maxInterior + 1), span.Ticks * 2 / (maxInterior * 2 + 3));
        List<DateTime>? coarsest = null;
        foreach (var step in Steps)
        {
            var first = (fromLocal + step.Ticks - 1) / step.Ticks * step.Ticks;
            if ((step.Ticks < minStep && step != Steps[^1]) || (toLocal - first) / step.Ticks > 64)
            {
                continue;
            }
            var list = new List<DateTime>(4);
            for (var t = first; t <= toLocal; t += step.Ticks)
            {
                var utc = new DateTime(t, DateTimeKind.Local).ToUniversalTime();
                if (utc - fromUtc >= minGap && toUtc - utc >= minGap)
                {
                    list.Add(utc);
                }
            }
            if (list.Count > maxInterior)
            {
                coarsest = list;
                continue;
            }
            if (list.Count > 0)
            {
                return list;
            }
        }
        // どの刻みでも収まらない(長い範囲で端を広く空けたとき): いちばん粗い刻みの真ん中の1つだけ
        return coarsest is null ? [] : [coarsest[coarsest.Count / 2]];
    }

    /// <summary>横の位置の時刻(描く所の外は端に寄せる)。</summary>
    public static DateTime TimeAt(double x, double plotLeft, double plotWidth, DateTime minUtc, DateTime maxUtc)
    {
        var f = plotWidth <= 0 ? 0 : Math.Clamp((x - plotLeft) / plotWidth, 0, 1);
        return minUtc.AddTicks((long)((maxUtc - minUtc).Ticks * f));
    }

    /// <summary>ドラッグの始めと終わりの位置から範囲を作る。短すぎるドラッグは null。</summary>
    public static (DateTime FromUtc, DateTime ToUtc)? Selection(double x0, double x1, double plotLeft, double plotWidth, DateTime minUtc, DateTime maxUtc)
    {
        var a = Math.Clamp(Math.Min(x0, x1), plotLeft, plotLeft + plotWidth);
        var b = Math.Clamp(Math.Max(x0, x1), plotLeft, plotLeft + plotWidth);
        if (b - a < MinDragPixels || maxUtc <= minUtc)
        {
            return null;
        }
        return (TimeAt(a, plotLeft, plotWidth, minUtc, maxUtc), TimeAt(b, plotLeft, plotWidth, minUtc, maxUtc));
    }
}

public class LineChart : FrameworkElement
{
    private IReadOnlyList<ChartSeries> _series = [];
    private IReadOnlyList<ChartMarker> _markers = [];
    private DateTime _xMin, _xMax;
    private Point? _hover;
    private Rect _plot;
    private double? _dragStart;
    private double _dragNow;
    private bool _enableRangeSelect;

    public LineChart()
    {
        ClipToBounds = true;
        Focusable = false;
        Loaded += (_, _) => SkinManager.Changed += InvalidateVisual;
        Unloaded += (_, _) => SkinManager.Changed -= InvalidateVisual;
    }

    /// <summary>軸のラベル(上下の端の値)を出す。小さいグラフでは消す。</summary>
    public bool ShowAxisLabels { get; set; } = true;

    /// <summary>下の時刻の軸を出す。高さが TimeAxis.MinHeight より低いときは、true でも出さない。</summary>
    public bool ShowTimeAxis { get; set; } = true;

    /// <summary>横にドラッグして範囲を選べるようにする(選んでいる間は帯を描き、離すと RangeSelected。Esc で取り消し)。</summary>
    public bool EnableRangeSelect
    {
        get => _enableRangeSelect;
        set
        {
            _enableRangeSelect = value;
            // キーボードでも範囲を変えられるよう(左右・+ と -・Esc は使う側が受ける)、Tab で止まる
            Focusable = value;
            KeyboardNavigation.SetIsTabStop(this, value);
            Cursor = value ? Cursors.Cross : null;
        }
    }

    /// <summary>ドラッグで選んだ範囲(UTC。from &lt; to)。</summary>
    public event Action<DateTime, DateTime>? RangeSelected;

    /// <summary>範囲を選んでいる途中か。</summary>
    public bool IsSelectingRange => _dragStart is not null;

    private (DateTime From, DateTime To)? _previewSelection;

    /// <summary>撮影用: ドラッグの途中の帯を、この範囲で描く(次の描画で位置に直す)。</summary>
    internal void PreviewSelection(DateTime fromUtc, DateTime toUtc)
    {
        _previewSelection = (fromUtc, toUtc);
        InvalidateVisual();
    }

    /// <summary>マウスを重ねたときの縦線と吹き出しを出す。</summary>
    public bool ShowHover { get; set; } = true;

    /// <summary>吹き出しの時刻の書式(ローカル時刻)。</summary>
    public string TimeFormat { get; set; } = "HH:mm:ss";

    /// <summary>データが1点も無いときに中央に出す文。</summary>
    public string EmptyText { get; set; } = "";

    public void SetData(IReadOnlyList<ChartSeries> series, DateTime xMinUtc, DateTime xMaxUtc, IReadOnlyList<ChartMarker>? markers = null)
    {
        _series = series;
        _markers = markers ?? [];
        _xMin = xMinUtc;
        _xMax = xMaxUtc;
        AutomationProperties.SetName(this, string.Join("、", series.Select(s =>
        {
            var last = LastFinite(s.Values);
            return last is null ? s.Name : $"{s.Name} {s.Format(last.Value)} {s.Unit}".TrimEnd();
        })));
        InvalidateVisual();
    }

    private static double? LastFinite(double[] values)
    {
        for (var i = values.Length - 1; i >= 0; i--)
        {
            if (double.IsFinite(values[i]))
            {
                return values[i];
            }
        }
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragStart is not null)
        {
            _dragNow = Math.Clamp(e.GetPosition(this).X, _plot.Left, _plot.Right);
            InvalidateVisual();
            return;
        }
        if (ShowHover)
        {
            _hover = e.GetPosition(this);
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        if (!EnableRangeSelect || _xMax <= _xMin || _plot.Width < 1 || p.X < _plot.Left || p.X > _plot.Right || p.Y < _plot.Top || p.Y > _plot.Bottom)
        {
            return;
        }
        Focus();
        // マウスを取れないと LostMouseCapture が来ず、帯が残ったままになるので始めない
        if (!CaptureMouse())
        {
            return;
        }
        _dragStart = _dragNow = p.X;
        _hover = null;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragStart is not { } start)
        {
            return;
        }
        var range = TimeAxis.Selection(start, _dragNow, _plot.Left, _plot.Width, _xMin, _xMax);
        CancelSelection();
        e.Handled = true;
        if (range is { } r)
        {
            RangeSelected?.Invoke(r.FromUtc, r.ToUtc);
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        CancelSelection();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && _dragStart is not null)
        {
            CancelSelection();
            e.Handled = true;
        }
    }

    /// <summary>選んでいる途中の範囲を捨てる(知らせは出さない)。</summary>
    public void CancelSelection()
    {
        if (_dragStart is null)
        {
            return;
        }
        _dragStart = null; // 先に消す(手放すと LostMouseCapture でもう一度呼ばれる)
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_hover is not null)
        {
            _hover = null;
            InvalidateVisual();
        }
    }

    private Brush Res(string key) => TryFindResource(key) as Brush ?? TryFindResource("Brush.Text") as Brush ?? SystemColors.WindowTextBrush;
    private double Num(string key, double fallback) => TryFindResource(key) is double d ? d : fallback;

    private static Pen MakePen(Brush brush, double thickness, double[]? dash = null, double opacity = 1)
    {
        if (opacity < 1)
        {
            brush = brush.Clone();
            brush.Opacity = opacity;
        }
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (dash is not null)
        {
            // 破線の長さは線の太さの倍数で指定する
            pen.DashStyle = new DashStyle(dash.Select(v => v / thickness), 0);
            pen.StartLineCap = pen.EndLineCap = PenLineCap.Flat;
            pen.DashCap = PenLineCap.Flat;
        }
        pen.Freeze();
        return pen;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 8 || h < 8)
        {
            return;
        }
        // 透明の地を塗って、線の無い所でもマウスを受ける
        dc.DrawRectangle(Res("Brush.Transparent"), null, new Rect(0, 0, w, h));

        var small = Num("Type.Small", 11);
        var sub = Res("Brush.Sub");
        var typeface = new Typeface(TryFindResource("Font.Body") as FontFamily ?? SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Text(string s, Brush brush, double size) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, brush, dpi);

        var ranges = new (double Min, double Max)?[2];
        for (var axis = 0; axis < 2; axis++)
        {
            ranges[axis] = AxisRange(axis);
        }

        // 軸のラベルの幅だけ左右を空ける
        double left = 0, right = 0;
        var labels = new FormattedText?[2, 2];
        if (ShowAxisLabels)
        {
            for (var axis = 0; axis < 2; axis++)
            {
                if (ranges[axis] is not { } r)
                {
                    continue;
                }
                var first = _series.First(s => s.Axis == axis);
                var unit = first.Unit.Length > 0 ? " " + first.Unit : "";
                labels[axis, 0] = Text(first.Format(r.Max) + unit, sub, small);
                labels[axis, 1] = Text(first.Format(r.Min) + unit, sub, small);
                var width = Math.Max(labels[axis, 0]!.Width, labels[axis, 1]!.Width) + 6;
                if (axis == 0)
                {
                    left = width;
                }
                else
                {
                    right = width;
                }
            }
        }
        // 下の時刻の軸の高さだけ下を空ける
        var span = (_xMax - _xMin).TotalSeconds;
        var timeFormat = TimeAxis.FormatFor(_xMax - _xMin);
        var timeAxis = ShowTimeAxis && h >= TimeAxis.MinHeight && span > 0;
        var axisHeight = timeAxis ? Text("0", sub, small).Height + 4 : 0;
        var plot = new Rect(left, 6, Math.Max(1, w - left - right), Math.Max(1, h - 12 - axisHeight));
        _plot = plot;
        if (_previewSelection is { } preview && span > 0)
        {
            _dragStart = plot.Left + (preview.From - _xMin).TotalSeconds / span * plot.Width;
            _dragNow = plot.Left + (preview.To - _xMin).TotalSeconds / span * plot.Width;
            _previewSelection = null;
        }

        var gridPen = MakePen(Res("Brush.Grid"), Num("Line.Thin", 1));
        var guide = new GuidelineSet();
        foreach (var f in new[] { 0.0, 0.5, 1.0 })
        {
            var y = Math.Round(plot.Top + plot.Height * f) + 0.5;
            guide.GuidelinesY.Add(y);
            dc.PushGuidelineSet(guide.Clone());
            dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            dc.Pop();
        }
        for (var axis = 0; axis < 2; axis++)
        {
            if (labels[axis, 0] is { } top && labels[axis, 1] is { } bottom)
            {
                var x = axis == 0 ? 0 : w - right + 6;
                dc.DrawText(top, new Point(x, plot.Top - 2));
                dc.DrawText(bottom, new Point(x, plot.Bottom - bottom.Height + 2));
            }
        }

        if (span <= 0)
        {
            return;
        }
        double X(DateTime t) => plot.Left + (t - _xMin).TotalSeconds / span * plot.Width;

        if (timeAxis)
        {
            DrawTimeAxis(dc, plot, timeFormat, sub, small, Text);
        }

        var any = false;
        var lineGlow = Num("Skin.LineGlow", 0);
        var fill = Num("Skin.Fill", 0);
        dc.PushClip(new RectangleGeometry(new Rect(plot.Left, 0, plot.Width, h)));
        foreach (var s in _series)
        {
            if (ranges[s.Axis] is not { } r || s.Times.Length == 0)
            {
                continue;
            }
            double Y(double v) => plot.Bottom - (Math.Clamp(v, r.Min, r.Max) - r.Min) / (r.Max - r.Min) * plot.Height;
            var (line, area) = Build(s, plot, X, Y);
            if (line is null)
            {
                continue;
            }
            any = true;
            var brush = Res(s.BrushKey);
            var thickness = Num(s.ThicknessKey, 1.5);
            if (s.Emphasis && fill > 0 && area is not null)
            {
                var areaBrush = brush.Clone();
                areaBrush.Opacity = fill;
                areaBrush.Freeze();
                dc.DrawGeometry(areaBrush, null, area);
            }
            if (s.Emphasis && lineGlow > 0)
            {
                dc.DrawGeometry(null, MakePen(brush, 8, null, lineGlow), line);
            }
            dc.DrawGeometry(null, MakePen(brush, thickness, s.Dash), line);
        }

        // 近い目印のラベルが重ならないよう、重なるときは下の段にずらす(6 段まで。「直近」の範囲では右端の今に集まる)
        var labelRowRight = new double[6];
        foreach (var m in _markers.OrderBy(m => m.At))
        {
            if (m.At < _xMin || m.At > _xMax)
            {
                continue;
            }
            var x = Math.Round(X(m.At)) + 0.5;
            var brush = Res(m.BrushKey);
            dc.DrawLine(MakePen(brush, 1.5, [4, 3]), new Point(x, plot.Top), new Point(x, plot.Bottom));
            var label = Text(m.Label, Res("Brush.Text"), small);
            var boxLeft = Math.Min(x + 3, plot.Right - label.Width - 8);
            var row = Array.FindIndex(labelRowRight, right => boxLeft >= right);
            if (row < 0)
            {
                // どの段も埋まっている: いちばん早く空く段に、前のラベルの右へずらして置く(右端からははみ出さない)
                row = Array.IndexOf(labelRowRight, labelRowRight.Min());
                boxLeft = Math.Min(labelRowRight[row], plot.Right - label.Width - 8);
            }
            var box = new Rect(boxLeft, plot.Top + row * (label.Height + 4), label.Width + 8, label.Height + 2);
            labelRowRight[row] = box.Right + 4;
            dc.DrawRectangle(Res("Brush.Bg"), MakePen(brush, 1), box);
            dc.DrawText(label, new Point(box.Left + 4, box.Top + 1));
        }
        dc.Pop();

        if (!any && EmptyText.Length > 0)
        {
            var empty = Text(EmptyText, sub, Num("Type.Caption", 12));
            dc.DrawText(empty, new Point(plot.Left + (plot.Width - empty.Width) / 2, plot.Top + (plot.Height - empty.Height) / 2));
        }

        if (_dragStart is { } start)
        {
            // 選んでいる範囲の薄い帯と、両端の線
            var accent = Res("Brush.Accent");
            var band = new Rect(Math.Min(start, _dragNow), plot.Top, Math.Abs(_dragNow - start), plot.Height);
            dc.PushOpacity(0.18);
            dc.DrawRectangle(accent, null, band);
            dc.Pop();
            var edge = MakePen(accent, Num("Line.Thin", 1));
            dc.DrawLine(edge, new Point(Math.Round(band.Left) + 0.5, plot.Top), new Point(Math.Round(band.Left) + 0.5, plot.Bottom));
            dc.DrawLine(edge, new Point(Math.Round(band.Right) + 0.5, plot.Top), new Point(Math.Round(band.Right) + 0.5, plot.Bottom));
        }
        else if (any && _hover is { } p && p.X >= plot.Left && p.X <= plot.Right)
        {
            DrawHover(dc, plot, p, span, Text);
        }
    }

    /// <summary>下の時刻の軸: 左端・右端(内側に寄せる)と、間のきりのよい時刻(中央に合わせる)。</summary>
    private void DrawTimeAxis(DrawingContext dc, Rect plot, string format, Brush brush, double size, Func<string, Brush, double, FormattedText> text)
    {
        string Label(DateTime utc) => utc.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);
        var y = plot.Bottom + 4;
        var leftLabel = text(Label(_xMin), brush, size);
        var rightLabel = text(Label(_xMax), brush, size);
        if (leftLabel.Width + rightLabel.Width + 16 > plot.Width)
        {
            return; // 両端も並ばない幅
        }
        dc.DrawText(leftLabel, new Point(plot.Left, y));
        dc.DrawText(rightLabel, new Point(plot.Right - rightLabel.Width, y));

        var labelWidth = Math.Max(leftLabel.Width, rightLabel.Width);
        var max = TimeAxis.MaxInterior(plot.Width, labelWidth);
        var span = _xMax - _xMin;
        // 端のラベルの幅と、真ん中に置くラベルの半分の幅、間を 16 px
        var minGap = TimeSpan.FromTicks((long)(span.Ticks * Math.Min(1, (labelWidth * 1.5 + 16) / plot.Width)));
        var tick = MakePen(Res("Brush.Grid"), Num("Line.Thin", 1));
        foreach (var t in TimeAxis.Ticks(_xMin, _xMax, max, minGap))
        {
            var x = plot.Left + (t - _xMin).Ticks / (double)span.Ticks * plot.Width;
            var label = text(Label(t), brush, size);
            var xr = Math.Round(x) + 0.5;
            dc.DrawLine(tick, new Point(xr, plot.Bottom), new Point(xr, plot.Bottom + 3));
            dc.DrawText(label, new Point(x - label.Width / 2, y));
        }
    }

    private (double Min, double Max)? AxisRange(int axis)
    {
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        bool hasValue = false, hasFixed = false;
        foreach (var s in _series.Where(s => s.Axis == axis))
        {
            for (var i = 0; i < s.Values.Length; i++)
            {
                var v = s.Values[i];
                if (double.IsFinite(v) && s.Times[i] >= _xMin && s.Times[i] <= _xMax)
                {
                    hasValue = true;
                    if (s.Range is null)
                    {
                        min = Math.Min(min, v);
                        max = Math.Max(max, v);
                    }
                }
            }
            if (s.Range is { } fixedRange)
            {
                hasFixed = true;
                min = Math.Min(min, fixedRange.Min);
                max = Math.Max(max, fixedRange.Max);
            }
        }
        // 値が1つも無い軸は、範囲もラベルも出さない(読めないセンサーを「0〜1」に見せない)
        if (!hasValue)
        {
            return null;
        }
        if (hasFixed)
        {
            return (min, max > min ? max : min + 1);
        }
        // 値から決める範囲は、きりのよい幅に広げて上下に余白を取る
        var spanValue = Math.Max(max - min, Math.Max(Math.Abs(max) * 0.02, 1e-6));
        var step = Math.Pow(10, Math.Floor(Math.Log10(spanValue)));
        step = spanValue / step >= 5 ? step : spanValue / step >= 2 ? step / 2 : step / 5;
        var lo = Math.Floor((min - spanValue * 0.08) / step) * step;
        var hi = Math.Ceiling((max + spanValue * 0.08) / step) * step;
        if (min >= 0 && lo < 0)
        {
            lo = 0;
        }
        return (lo, hi > lo ? hi : lo + step);
    }

    /// <summary>線と、線の下の面の形を作る。点が多いときは横 1 画素ごとに最小と最大だけを残す。</summary>
    private (Geometry? Line, Geometry? Area) Build(ChartSeries s, Rect plot, Func<DateTime, double> x, Func<double, double> y)
    {
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        var drew = false;
        using (var lc = line.Open())
        using (var ac = area.Open())
        {
            var run = new List<Point>(256);
            void Flush()
            {
                if (run.Count == 1)
                {
                    // 1点だけの区間は短い横線にして見えるようにする
                    run.Add(new Point(run[0].X + 1, run[0].Y));
                }
                if (run.Count >= 2)
                {
                    lc.BeginFigure(run[0], false, false);
                    lc.PolyLineTo(run.Skip(1).ToList(), true, true);
                    ac.BeginFigure(new Point(run[0].X, plot.Bottom), true, true);
                    ac.PolyLineTo(run, false, false);
                    ac.LineTo(new Point(run[^1].X, plot.Bottom), false, false);
                    drew = true;
                }
                run.Clear();
            }

            var dense = s.Times.Length > plot.Width * 3;
            double bucketX = double.NaN, bMin = 0, bMax = 0, bFirst = 0, bLast = 0;
            void FlushBucket()
            {
                if (double.IsNaN(bucketX))
                {
                    return;
                }
                run.Add(new Point(bucketX, bFirst));
                if (bMin != bMax)
                {
                    // 画面では下が大きい Y。区間の中の振れ幅を縦の線として残す
                    run.Add(new Point(bucketX, bMax));
                    run.Add(new Point(bucketX, bMin));
                    run.Add(new Point(bucketX, bLast));
                }
                bucketX = double.NaN;
            }

            for (var i = 0; i < s.Times.Length; i++)
            {
                var t = s.Times[i];
                if (t < _xMin.AddSeconds(-5) || t > _xMax.AddSeconds(5))
                {
                    continue;
                }
                var v = s.Values[i];
                if (!double.IsFinite(v))
                {
                    FlushBucket();
                    Flush();
                    continue;
                }
                var px = x(t);
                var py = y(v);
                if (!dense)
                {
                    run.Add(new Point(px, py));
                    continue;
                }
                var col = Math.Floor(px);
                if (col != bucketX)
                {
                    FlushBucket();
                    bucketX = col;
                    bMin = bMax = bFirst = bLast = py;
                }
                else
                {
                    bMin = Math.Min(bMin, py);
                    bMax = Math.Max(bMax, py);
                    bLast = py;
                }
            }
            FlushBucket();
            Flush();
        }
        if (!drew)
        {
            return (null, null);
        }
        line.Freeze();
        area.Freeze();
        return (line, area);
    }

    private void DrawHover(DrawingContext dc, Rect plot, Point p, double span, Func<string, Brush, double, FormattedText> text)
    {
        var at = _xMin.AddSeconds((p.X - plot.Left) / plot.Width * span);
        var sub = Res("Brush.Sub");
        var x = Math.Round(p.X) + 0.5;
        dc.DrawLine(MakePen(sub, Num("Line.Thin", 1)), new Point(x, plot.Top), new Point(x, plot.Bottom));

        var caption = Num("Type.Caption", 12);
        var lines = new List<FormattedText> { text(at.ToLocalTime().ToString(TimeFormat, CultureInfo.InvariantCulture), sub, caption) };
        foreach (var s in _series)
        {
            var i = Nearest(s.Times, at);
            // 取得の間隔の数倍より離れた点は「その時刻の値」として出さない
            var near = i >= 0 && Math.Abs((s.Times[i] - at).TotalSeconds) <= Math.Max(span / plot.Width * 12, 2);
            var value = near && double.IsFinite(s.Values[i]) ? $"{s.Format(s.Values[i])} {s.Unit}".TrimEnd() : "—";
            lines.Add(text($"{s.Name}  {value}", Res(s.BrushKey), caption));
        }
        var width = lines.Max(l => l.Width) + 16;
        var height = lines.Sum(l => l.Height) + 12;
        var bx = p.X + 12 + width > plot.Right ? p.X - 12 - width : p.X + 12;
        var by = Math.Clamp(p.Y - height / 2, plot.Top, Math.Max(plot.Top, plot.Bottom - height));
        var radius = TryFindResource("Radius.ControlValue") is double r ? r : 0;
        dc.DrawRoundedRectangle(Res("Brush.Surface"), MakePen(Res("Brush.Stroke"), Num("Line.Thin", 1)), new Rect(bx, by, width, height), radius, radius);
        var ty = by + 6;
        foreach (var l in lines)
        {
            dc.DrawText(l, new Point(bx + 8, ty));
            ty += l.Height;
        }
    }

    private static int Nearest(DateTime[] times, DateTime at)
    {
        if (times.Length == 0)
        {
            return -1;
        }
        var i = Array.BinarySearch(times, at);
        if (i >= 0)
        {
            return i;
        }
        i = ~i;
        if (i == 0)
        {
            return 0;
        }
        if (i >= times.Length)
        {
            return times.Length - 1;
        }
        return (at - times[i - 1]) <= (times[i] - at) ? i - 1 : i;
    }
}
