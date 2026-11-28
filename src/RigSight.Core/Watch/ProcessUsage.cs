// 2回のプロセスの一覧の読み取りから、CPU 使用率の上位とワーキングセットの上位を作る(FR-64・E-33)。
// CPU 使用率 = CPU 時間の差 ÷ 経過秒数 ÷ 論理 CPU 数。前回と今回の両方にある PID だけを出す(終わった物は消え、始まった物は次の回から)。
// PID 0(アイドル)は CPU の順位から外す。同じ名前でも PID ごとに別の行。
using RigSight.Core.Model;

namespace RigSight.Core.Watch;

/// <param name="Value">CPU なら %、メモリならバイト。</param>
public sealed record ProcessUsageRow(long Pid, string Name, double Value);

public sealed record ProcessUsageResult(IReadOnlyList<ProcessUsageRow> TopCpu, IReadOnlyList<ProcessUsageRow> TopMemory)
{
    public static ProcessUsageResult Empty { get; } = new([], []);
}

public static class ProcessUsage
{
    public const int DefaultTop = 5;

    public static ProcessUsageResult Compute(
        IReadOnlyList<ProcessSample> previous, IReadOnlyList<ProcessSample> current,
        double elapsedSeconds, int logicalCpus, int top = DefaultTop)
    {
        if (elapsedSeconds <= 0 || logicalCpus <= 0)
        {
            return ProcessUsageResult.Empty;
        }
        var before = new Dictionary<long, ProcessSample>();
        foreach (var p in previous)
        {
            before.TryAdd(p.Pid, p);
        }
        // PID が使い回されて別のプロセスになった物(名前が違う・CPU 時間が減った)は新しいプロセスとして扱う
        var alive = current
            .Select(p => (Now: p, Before: before.GetValueOrDefault(p.Pid)))
            .Where(x => x.Before is { } b && b.Name == x.Now.Name && x.Now.CpuTime100ns >= b.CpuTime100ns)
            .ToList();

        var cpu = alive
            .Where(x => x.Now.Pid != 0)
            .Select(x => new ProcessUsageRow(x.Now.Pid, x.Now.Name,
                (x.Now.CpuTime100ns - x.Before!.CpuTime100ns) / 1e7 / elapsedSeconds / logicalCpus * 100))
            .OrderByDescending(r => r.Value).ThenBy(r => r.Pid)
            .Take(top)
            .ToList();
        var memory = alive
            .Select(x => new ProcessUsageRow(x.Now.Pid, x.Now.Name, x.Now.WorkingSetBytes))
            .OrderByDescending(r => r.Value).ThenBy(r => r.Pid)
            .Take(top)
            .ToList();
        return new ProcessUsageResult(cpu, memory);
    }
}
