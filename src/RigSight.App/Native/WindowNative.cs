// オーバーレイの窓の拡張スタイル(クリックを通す・前面にならない・タスクバーに出ない)、最前面の付け直し、物理ピクセルでの移動。
// どのメソッドも WPF の自分の Window を受け、そこから取った自分の HWND にだけ呼ぶ。HWND を外から受け取る口は作らない。
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RigSight.App.Native;

internal static partial class WindowNative
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoZOrder = 0x4, SwpNoActivate = 0x10;
    private static readonly nint HwndTopmost = -1;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowPos")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private static nint Handle(Window w) => new WindowInteropHelper(w).Handle;

    /// <summary>SourceInitialized で呼ぶ。クリックを通す・前面にならない・タスクバーに出ない。WS_EX_LAYERED と WS_EX_TOPMOST は WPF が付ける。</summary>
    public static void AddOverlayStyles(Window w)
    {
        var h = Handle(w);
        if (h == 0)
        {
            return;
        }
        long ex = GetWindowLongPtr(h, GwlExStyle);
        SetWindowLongPtr(h, GwlExStyle, (nint)(ex | WsExTransparent | WsExNoActivate | WsExToolWindow));
    }

    /// <summary>最前面を付け直す(位置・大きさ・前面の窓は変えない)。</summary>
    public static void ReassertTopmost(Window w)
    {
        var h = Handle(w);
        if (h != 0)
        {
            SetWindowPos(h, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    /// <summary>左上を物理ピクセルで動かす(大きさ・重なりの順は変えず、前面にもしない)。</summary>
    public static void MoveTo(Window w, int x, int y)
    {
        var h = Handle(w);
        if (h != 0)
        {
            SetWindowPos(h, 0, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
        }
    }
}
