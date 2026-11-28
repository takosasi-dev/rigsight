// トレイの P/Invoke: エクスプローラーの再起動の合図を昇格したプロセスで受ける(D-12)、作り直したアイコンのハンドルを消す(E-21)。
using System.Runtime.InteropServices;

namespace RigSight.App.Native;

internal static partial class TrayNative
{
    private const uint MsgFltAllow = 1;

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeWindowMessageFilterEx(nint hwnd, uint message, uint action, nint changeFilterStruct);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(nint icon);

    /// <summary>hwnd に、非昇格のエクスプローラーからの TaskbarCreated を通す。戻り値は (メッセージの番号, 成否, GetLastError)。</summary>
    public static (uint Message, bool Ok, int Error) AllowTaskbarCreated(nint hwnd)
    {
        var message = RegisterWindowMessage("TaskbarCreated");
        if (message == 0)
        {
            return (0, false, Marshal.GetLastPInvokeError());
        }
        var ok = ChangeWindowMessageFilterEx(hwnd, message, MsgFltAllow, 0);
        return (message, ok, ok ? 0 : Marshal.GetLastPInvokeError());
    }
}
