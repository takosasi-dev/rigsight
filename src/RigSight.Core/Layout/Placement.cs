// 窓の位置が今のモニタ構成で見えるかの判定と、見えないときの戻し先(仕様書 FR-43・E-17)。
// モニタの作業領域は引数で受ける(WPF・WinForms の型は使わない)。小窓は主モニタの右上、メイン画面は主モニタの中央へ戻す。
namespace RigSight.Core.Layout;

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;

    /// <summary>面積のある重なりがあるか(辺が接するだけは重ならない)。</summary>
    public bool Overlaps(RectD other) =>
        X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;
}

public sealed record MonitorArea(RectD WorkArea, bool IsPrimary);

public static class Placement
{
    /// <summary>どれかのモニタの作業領域に重なれば見える。</summary>
    public static bool IsVisible(RectD rect, IReadOnlyList<MonitorArea> monitors) =>
        monitors.Any(m => rect.Overlaps(m.WorkArea));

    /// <summary>主モニタの作業領域。主の印が無ければ最初のモニタ。モニタが無ければ null。</summary>
    public static RectD? PrimaryWorkArea(IReadOnlyList<MonitorArea> monitors) =>
        (monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault())?.WorkArea;

    /// <summary>小窓の位置。覚えていない(null)か見えないなら、主モニタの作業領域の右上。</summary>
    public static RectD Mini(double? left, double? top, double width, double height, IReadOnlyList<MonitorArea> monitors) =>
        Place(left, top, width, height, monitors, wa => new RectD(wa.Right - width, wa.Y, width, height));

    /// <summary>メイン画面の位置。覚えていない(null)か見えないなら、主モニタの作業領域の中央。</summary>
    public static RectD MainWindow(double? left, double? top, double width, double height, IReadOnlyList<MonitorArea> monitors) =>
        Place(left, top, width, height, monitors,
            wa => new RectD(wa.X + (wa.Width - width) / 2, wa.Y + (wa.Height - height) / 2, width, height));

    private static RectD Place(double? left, double? top, double width, double height,
        IReadOnlyList<MonitorArea> monitors, Func<RectD, RectD> fallback)
    {
        if (left is { } x && top is { } y)
        {
            var rect = new RectD(x, y, width, height);
            if (IsVisible(rect, monitors))
            {
                return rect;
            }
        }
        return PrimaryWorkArea(monitors) is { } wa ? fallback(wa) : new RectD(0, 0, width, height);
    }
}
