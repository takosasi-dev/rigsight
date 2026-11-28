// ホットキーの登録と解除の P/Invoke(仕様書 9.9)。WM_HOTKEY を受けるのは Host/HotkeyService の隠しウィンドウ。
using System.Runtime.InteropServices;

namespace RigSight.App.Native;

internal static partial class Hotkeys
{
    public const int WmHotkey = 0x0312;
    public const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8, ModNoRepeat = 0x4000;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint hWnd, int id, uint modifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint hWnd, int id);
}
