// 最後の入力の時刻(GetLastInputInfo。FR-91・E-47)。今のセッションの入力だけを返す。
// GetLastInputInfo の時刻は 32 ビットのティック(約 49.7 日で折り返す)なので、差は 32 ビットで取る。
using System.Runtime.InteropServices;

namespace RigSight.App.Native;

internal static partial class InputNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint CbSize;
        public uint DwTime;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInputInfo info);

    /// <summary>最後の入力の UTC の時刻。読めなければ utcNow(入力があったものとして扱い、放置の通知を出さない)。</summary>
    public static DateTime LastInputUtc(DateTime utcNow)
    {
        var info = new LastInputInfo { CbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? utcNow - IdleFor(Environment.TickCount64, info.DwTime) : utcNow;
    }

    /// <summary>今のティック(64 ビット)と最後の入力のティック(32 ビット)から、入力が無い長さ。
    /// 最後の入力が今より後に見えるとき(読む間の競り合い)は 0。</summary>
    internal static TimeSpan IdleFor(long tickCount64, uint lastInputTick)
    {
        var diff = unchecked((uint)tickCount64 - lastInputTick);
        return diff > int.MaxValue ? TimeSpan.Zero : TimeSpan.FromMilliseconds(diff);
    }
}
