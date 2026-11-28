// 構成図の並べ方と線。頂点を上の中央に、その下に箱を横に並べ、箱の子は下に縦に積む(組織図の形)。
// 線は箱の位置から自分で描く。幅が足りないときは列を細くし、それでも足りなければ横に伸びる(外側でスクロールする)。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RigSight.App.Themes;

namespace RigSight.App.Pages.Topology;

internal sealed class TreePanel : Panel
{
    private const double RootWidth = 380;
    private const double RootGap = 44;      // 頂点と、その下の箱の間
    private const double ColumnGap = 16;
    private const double MinColumn = 168;
    private const double MaxColumn = 280;
    private const double LeafIndent = 28;   // 子の箱を右にずらす幅(左に幹の線を通す)
    private const double LeafGap = 8;
    private const double GroupGap = 14;     // 箱と、最初の子の間

    /// <summary>-1 は頂点。0 以上は列の番号。</summary>
    public static readonly DependencyProperty ColumnProperty =
        DependencyProperty.RegisterAttached("Column", typeof(int), typeof(TreePanel), new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>列の中の、子の箱(列の先頭の箱の下に積む)。</summary>
    public static readonly DependencyProperty IsLeafProperty =
        DependencyProperty.RegisterAttached("IsLeaf", typeof(bool), typeof(TreePanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>外側(スクロールする入れ物)の見えている幅。横スクロールの中では幅が無限で測られるので、列の幅はこの値に合わせる。</summary>
    public static readonly DependencyProperty ViewportWidthProperty =
        DependencyProperty.Register(nameof(ViewportWidth), typeof(double), typeof(TreePanel), new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double ViewportWidth
    {
        get => (double)GetValue(ViewportWidthProperty);
        set => SetValue(ViewportWidthProperty, value);
    }

    public static void SetColumn(UIElement element, int value) => element.SetValue(ColumnProperty, value);
    public static int GetColumn(UIElement element) => (int)element.GetValue(ColumnProperty);
    public static void SetIsLeaf(UIElement element, bool value) => element.SetValue(IsLeafProperty, value);
    public static bool GetIsLeaf(UIElement element) => (bool)element.GetValue(IsLeafProperty);

    private readonly List<(Rect Group, List<Rect> Leaves)> _columns = [];
    private Rect _root;
    private string _drawn = "";

    public TreePanel()
    {
        Loaded += (_, _) => SkinManager.Changed += InvalidateVisual;
        Unloaded += (_, _) => SkinManager.Changed -= InvalidateVisual;
    }

    private int ColumnCount => InternalChildren.Cast<UIElement>().Select(GetColumn).DefaultIfEmpty(-1).Max() + 1;

    private static double ColumnWidth(double available, int columns)
    {
        if (columns <= 0)
        {
            return MinColumn;
        }
        var fit = double.IsInfinity(available) ? MaxColumn : (available - ColumnGap * (columns - 1)) / columns;
        return Math.Clamp(fit, MinColumn, MaxColumn);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = ColumnCount;
        var width = ColumnWidth(double.IsInfinity(availableSize.Width) ? ViewportWidth : availableSize.Width, columns);
        var total = Math.Max(RootWidth, columns * width + ColumnGap * Math.Max(0, columns - 1));
        double rootHeight = 0;
        var heights = new double[Math.Max(1, columns)];
        foreach (UIElement child in InternalChildren)
        {
            var column = GetColumn(child);
            if (column < 0)
            {
                child.Measure(new Size(RootWidth, double.PositiveInfinity));
                rootHeight = child.DesiredSize.Height;
            }
            else if (GetIsLeaf(child))
            {
                child.Measure(new Size(width - LeafIndent, double.PositiveInfinity));
                heights[column] += child.DesiredSize.Height + LeafGap;
            }
            else
            {
                child.Measure(new Size(width, double.PositiveInfinity));
                heights[column] += child.DesiredSize.Height + GroupGap;
            }
        }
        return new Size(total, rootHeight + RootGap + heights.Max());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = ColumnCount;
        var width = ColumnWidth(finalSize.Width, columns);
        var total = columns * width + ColumnGap * Math.Max(0, columns - 1);
        var x0 = Math.Max(0, (finalSize.Width - total) / 2);
        _columns.Clear();
        for (var i = 0; i < columns; i++)
        {
            _columns.Add((Rect.Empty, []));
        }

        double rootBottom = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (GetColumn(child) < 0)
            {
                _root = new Rect(Math.Max(0, (finalSize.Width - RootWidth) / 2), 0, Math.Min(RootWidth, finalSize.Width), child.DesiredSize.Height);
                child.Arrange(_root);
                rootBottom = _root.Bottom;
            }
        }
        var y = new double[Math.Max(1, columns)];
        Array.Fill(y, rootBottom + RootGap);
        foreach (UIElement child in InternalChildren)
        {
            var column = GetColumn(child);
            if (column < 0)
            {
                continue;
            }
            var left = x0 + column * (width + ColumnGap);
            if (GetIsLeaf(child))
            {
                var rect = new Rect(left + LeafIndent, y[column], width - LeafIndent, child.DesiredSize.Height);
                child.Arrange(rect);
                _columns[column].Leaves.Add(rect);
                y[column] = rect.Bottom + LeafGap;
            }
            else
            {
                var rect = new Rect(left, y[column], width, child.DesiredSize.Height);
                child.Arrange(rect);
                _columns[column] = (rect, _columns[column].Leaves);
                y[column] = rect.Bottom + GroupGap;
            }
        }

        // 箱の位置が変わったら、配置が済んだ後で線を描き直す(大きさが同じだと描き直しが走らないため)
        var stamp = string.Join('|', _columns.Select(c => c.Group + ":" + string.Join(',', c.Leaves))) + _root;
        if (stamp != _drawn)
        {
            _drawn = stamp;
            Dispatcher.BeginInvoke(InvalidateVisual);
        }
        return finalSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_columns.Count == 0 || _root.IsEmpty)
        {
            return;
        }
        var brush = TryFindResource("Brush.Sub") as Brush ?? SystemColors.GrayTextBrush;
        var thickness = TryFindResource("Line.Series") is double t ? t : 1.5;
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        static double Snap(double v) => Math.Round(v) + 0.5;

        var groups = _columns.Where(c => !c.Group.IsEmpty).ToList();
        if (groups.Count == 0)
        {
            return;
        }
        var rootX = Snap(_root.Left + _root.Width / 2);
        var busY = Snap(_root.Bottom + RootGap / 2);
        var centers = groups.Select(g => Snap(g.Group.Left + g.Group.Width / 2)).ToList();
        // 頂点から下へ、横の線、各列へ下ろす線
        dc.DrawLine(pen, new Point(rootX, _root.Bottom), new Point(rootX, busY));
        dc.DrawLine(pen, new Point(Math.Min(rootX, centers[0]), busY), new Point(Math.Max(rootX, centers[^1]), busY));
        for (var i = 0; i < groups.Count; i++)
        {
            dc.DrawLine(pen, new Point(centers[i], busY), new Point(centers[i], groups[i].Group.Top));
        }
        // 列の中: 箱の左下から幹を下ろし、子の箱の左へ枝を出す
        foreach (var (group, leaves) in groups)
        {
            if (leaves.Count == 0)
            {
                continue;
            }
            var trunkX = Snap(group.Left + LeafIndent / 2);
            var lastY = Snap(leaves[^1].Top + Math.Min(leaves[^1].Height / 2, 28));
            dc.DrawLine(pen, new Point(trunkX, group.Bottom), new Point(trunkX, lastY));
            foreach (var leaf in leaves)
            {
                var y = Snap(leaf.Top + Math.Min(leaf.Height / 2, 28));
                dc.DrawLine(pen, new Point(trunkX, y), new Point(leaf.Left, y));
            }
        }
    }
}
