// オーバーレイの窓(仕様書 D-9・FR-41〜FR-43・E-18・E-40)。自分のプロセスの、最前面・クリックを通す・前面にならない透明な窓。
// 中身は OverlayView だけで、ボタン・入力欄・スクロールバーを置かない。最前面は 2 秒ごとに付け直す(自分の窓にだけ)。
// 位置はプリセットのモニタ(外されていれば主モニタ)の作業領域の基準の位置 + ずれで、物理ピクセルで置く。
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RigSight.App.Native;
using RigSight.App.Services;
using RigSight.Core.Layout;
using RigSight.Core.Settings;

namespace RigSight.App.Windows;

public sealed class OverlayWindow : Window
{
    private readonly DispatcherTimer _topmost;
    private bool _placing;
    private (int X, int Y)? _placedAt;

    public OverlayWindow(AppServices services)
    {
        Title = "RigSight オーバーレイ";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SetResourceReference(BackgroundProperty, "Brush.Transparent");
        View = new OverlayView(services);
        Content = View;

        _topmost = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _topmost.Tick += (_, _) => WindowNative.ReassertTopmost(this);
        SourceInitialized += (_, _) => WindowNative.AddOverlayStyles(this);
        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Place();
    }

    public OverlayView View { get; }

    public OverlayPreset? Preset { get; private set; }

    /// <summary>プリセットを当てて置き直す。</summary>
    public void Apply(OverlayPreset preset)
    {
        Preset = preset;
        View.SetPreset(preset);
        Place();
    }

    /// <summary>出す。窓を作ってから置き、表示し、最前面の付け直しを始める。</summary>
    public void ShowOverlay()
    {
        new WindowInteropHelper(this).EnsureHandle();
        Place();
        Show();
        WindowNative.ReassertTopmost(this);
        _topmost.Start();
        Place();
    }

    public void HideOverlay()
    {
        _topmost.Stop();
        View.ClearTransient();
        Hide();
    }

    /// <summary>今のプリセットの位置に置く。モニタへ移してから拡大率を読み、大きさを物理ピクセルに直す。</summary>
    /// <param name="force">前に置いた位置を忘れて置き直す(モニタの構成が変わり、Windows が窓を動かしたとき)。</param>
    public void Place(bool force = false)
    {
        if (force)
        {
            _placedAt = null;
        }
        if (_placing || Preset is not { } preset || new WindowInteropHelper(this).Handle == 0)
        {
            return;
        }
        _placing = true;
        try
        {
            var work = Monitors.Find(preset.MonitorDeviceName).WorkPx;
            if (_placedAt is not { } at || !Inside(work, at.X, at.Y))
            {
                MoveTo((int)work.X, (int)work.Y);
            }
            var dpi = VisualTreeHelper.GetDpi(this);
            var center = Alignment(preset.Position).Horizontal == HorizontalAlignment.Center;
            // 横一列の折り返しの幅と、収まる高さ(E-41)。中身はこの制約で組まれる
            MaxWidth = Math.Max(1, work.Width / dpi.DpiScaleX - (center ? 0 : preset.OffsetX));
            MaxHeight = Math.Max(1, work.Height / dpi.DpiScaleY - preset.OffsetY);
            UpdateLayout();
            var (x, y) = Anchor(preset.Position, work, ActualWidth * dpi.DpiScaleX, ActualHeight * dpi.DpiScaleY,
                preset.OffsetX * dpi.DpiScaleX, preset.OffsetY * dpi.DpiScaleY);
            if (_placedAt != (x, y))
            {
                MoveTo(x, y);
            }
        }
        finally
        {
            _placing = false;
        }
    }

    private void MoveTo(int x, int y)
    {
        WindowNative.MoveTo(this, x, y);
        _placedAt = (x, y);
    }

    private static bool Inside(RectD r, int x, int y) => x >= r.X && x < r.Right && y >= r.Y && y < r.Bottom;

    /// <summary>基準の位置の、横と縦のそろえ方。</summary>
    internal static (HorizontalAlignment Horizontal, VerticalAlignment Vertical) Alignment(OverlayPosition position) => position switch
    {
        OverlayPosition.TopCenter => (HorizontalAlignment.Center, VerticalAlignment.Top),
        OverlayPosition.TopRight => (HorizontalAlignment.Right, VerticalAlignment.Top),
        OverlayPosition.BottomLeft => (HorizontalAlignment.Left, VerticalAlignment.Bottom),
        OverlayPosition.BottomCenter => (HorizontalAlignment.Center, VerticalAlignment.Bottom),
        OverlayPosition.BottomRight => (HorizontalAlignment.Right, VerticalAlignment.Bottom),
        _ => (HorizontalAlignment.Left, VerticalAlignment.Top),
    };

    /// <summary>作業領域の中の左上(物理ピクセル)。中央の基準では横のずれを使わない。</summary>
    internal static (int X, int Y) Anchor(OverlayPosition position, RectD work, double width, double height, double offsetX, double offsetY)
    {
        var (h, v) = Alignment(position);
        var x = h switch
        {
            HorizontalAlignment.Left => work.X + offsetX,
            HorizontalAlignment.Center => work.X + (work.Width - width) / 2,
            _ => work.Right - width - offsetX,
        };
        var y = v == VerticalAlignment.Top ? work.Y + offsetY : work.Bottom - height - offsetY;
        return ((int)Math.Round(x), (int)Math.Round(y));
    }
}
