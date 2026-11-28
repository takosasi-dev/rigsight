// 接続中のモニタの一覧。WinForms の Screen から読む(P/Invoke にしない)。
// 位置は物理ピクセルで持ち、WPF の座標(DIP)に直した作業領域も出す。
using RigSight.Core.Layout;

namespace RigSight.App.Services;

/// <param name="BoundsPx">モニタ全体(物理ピクセル)。</param>
/// <param name="WorkPx">作業領域(タスクバーを除いた所。物理ピクセル)。</param>
public sealed record MonitorDescriptor(string DeviceName, bool IsPrimary, RectD BoundsPx, RectD WorkPx);

public static class Monitors
{
    public static IReadOnlyList<MonitorDescriptor> All() =>
    [
        .. System.Windows.Forms.Screen.AllScreens.Select(s => new MonitorDescriptor(
            s.DeviceName, s.Primary,
            new RectD(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height),
            new RectD(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height))),
    ];

    /// <summary>主モニタの拡大率(1.25 など)。WPF の座標は主モニタの拡大率で数える。</summary>
    public static double PrimaryScale()
    {
        var primary = System.Windows.Forms.Screen.PrimaryScreen;
        var dipWidth = System.Windows.SystemParameters.PrimaryScreenWidth;
        return primary is null || dipWidth <= 0 ? 1.0 : primary.Bounds.Width / dipWidth;
    }

    /// <summary>作業領域を WPF の座標(DIP)に直した一覧。位置が見えるかの判定(Placement)に渡す。</summary>
    public static IReadOnlyList<MonitorArea> WorkAreasDip()
    {
        var scale = PrimaryScale();
        return [.. All().Select(m => new MonitorArea(
            new RectD(m.WorkPx.X / scale, m.WorkPx.Y / scale, m.WorkPx.Width / scale, m.WorkPx.Height / scale), m.IsPrimary))];
    }

    /// <summary>名前のモニタ。外されていれば主モニタ(E-18・E-40)。</summary>
    public static MonitorDescriptor Find(string? deviceName)
    {
        var all = All();
        return all.FirstOrDefault(m => m.DeviceName == deviceName)
            ?? all.FirstOrDefault(m => m.IsPrimary)
            ?? all[0];
    }
}
