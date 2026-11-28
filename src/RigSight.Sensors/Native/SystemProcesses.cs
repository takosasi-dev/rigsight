// システム全体のプロセスの一覧(名前・PID・CPU 時間・ワーキングセット)を、1回の問い合わせで読む。
// 他のプロセスのハンドルは開かない。x64 の構造体の並びを前提にする。
using System.Runtime.InteropServices;
using RigSight.Core.Model;

namespace RigSight.Sensors.Native;

public sealed partial class SystemProcesses : IProcessSource
{
    private const int SystemProcessInformation = 5;
    private const uint StatusInfoLengthMismatch = 0xC0000004;

    // SYSTEM_PROCESS_INFORMATION(x64)の各項目の位置
    private const int OffNext = 0;
    private const int OffUserTime = 40;
    private const int OffKernelTime = 48;
    private const int OffNameLength = 56;
    private const int OffNameBuffer = 64;
    private const int OffPid = 80;
    private const int OffWorkingSet = 144;

    [LibraryImport("ntdll.dll")]
    private static partial uint NtQuerySystemInformation(int infoClass, nint buffer, uint length, out uint returnLength);

    public IReadOnlyList<ProcessSample> Snapshot()
    {
        if (!Environment.Is64BitProcess)
        {
            throw new PlatformNotSupportedException("x64 のプロセスでだけ使えます");
        }
        uint size = 1 << 20;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                var status = NtQuerySystemInformation(SystemProcessInformation, buffer, size, out var needed);
                if (status == StatusInfoLengthMismatch)
                {
                    size = Math.Max(needed + (64 << 10), size * 2);
                    continue;
                }
                if (status != 0)
                {
                    throw new InvalidOperationException($"プロセスの一覧を読めませんでした(状態 0x{status:X8})");
                }
                return Parse(buffer, (int)size);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        throw new InvalidOperationException("プロセスの一覧が大きすぎて読めませんでした");
    }

    private static List<ProcessSample> Parse(nint buffer, int size)
    {
        var list = new List<ProcessSample>(256);
        var offset = 0;
        while (offset + OffWorkingSet + 8 <= size)
        {
            var entry = buffer + offset;
            var pid = Marshal.ReadInt64(entry, OffPid);
            var cpu = Marshal.ReadInt64(entry, OffUserTime) + Marshal.ReadInt64(entry, OffKernelTime);
            var workingSet = Marshal.ReadInt64(entry, OffWorkingSet);
            var nameLength = (ushort)Marshal.ReadInt16(entry, OffNameLength);
            var namePtr = Marshal.ReadIntPtr(entry, OffNameBuffer);
            var name = namePtr != 0 && nameLength > 0
                ? Marshal.PtrToStringUni(namePtr, nameLength / 2) ?? ""
                : pid == 0 ? "System Idle Process" : "System";
            list.Add(new ProcessSample(pid, name, cpu, workingSet));

            var next = Marshal.ReadInt32(entry, OffNext);
            if (next <= 0)
            {
                break;
            }
            offset += next;
        }
        return list;
    }
}
