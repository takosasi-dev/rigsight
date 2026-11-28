// ProcessUsage の試験(AC-65・E-33・FR-64): 使用率の計算、終わった・始まったプロセス、PID 0、同じ名前の別 PID。
using RigSight.Core.Model;
using RigSight.Core.Watch;

namespace RigSight.Core.Tests.Watch;

public sealed class ProcessUsageTests
{
    private const long Sec = 10_000_000; // 100 ns 単位の 1 秒

    private static ProcessSample P(long pid, string name, double cpuSeconds, long ws = 0) => new(pid, name, (long)(cpuSeconds * Sec), ws);

    [Theory]
    [InlineData(2.0, 8, 4.0, 25.0)]
    [InlineData(2.0, 8, 0.0, 0.0)]
    [InlineData(1.0, 4, 1.0, 25.0)]
    [InlineData(2.0, 1, 2.0, 100.0)]
    public void Compute_CpuTimeDelta_IsDividedByElapsedAndCpus(double elapsed, int cpus, double deltaSeconds, double expectedPct)
    {
        var r = ProcessUsage.Compute([P(10, "game.exe", 100)], [P(10, "game.exe", 100 + deltaSeconds)], elapsed, cpus);
        Assert.Equal(expectedPct, Assert.Single(r.TopCpu).Value, 9);
    }

    [Fact]
    public void Compute_EndedAndNewProcesses_FollowE33()
    {
        var before = new[] { P(10, "a.exe", 1, 100), P(11, "ended.exe", 1, 900) };
        var now = new[] { P(10, "a.exe", 2, 100), P(12, "new.exe", 50, 5000) };
        var r = ProcessUsage.Compute(before, now, 2, 8);
        Assert.Equal([10L], r.TopCpu.Select(x => x.Pid));
        Assert.Equal([10L], r.TopMemory.Select(x => x.Pid));

        // 次の回には新しいプロセスも出る
        var next = ProcessUsage.Compute(now, [P(10, "a.exe", 2, 100), P(12, "new.exe", 52, 5000)], 2, 8);
        Assert.Equal([12L, 10L], next.TopCpu.Select(x => x.Pid));
        Assert.Equal([12L, 10L], next.TopMemory.Select(x => x.Pid));
    }

    [Fact]
    public void Compute_IdlePid0_NotInCpuRanking()
    {
        var r = ProcessUsage.Compute([P(0, "Idle", 0), P(4, "System", 0)], [P(0, "Idle", 14), P(4, "System", 0.1)], 2, 8);
        Assert.Equal([4L], r.TopCpu.Select(x => x.Pid));
    }

    [Fact]
    public void Compute_SameNameDifferentPids_SeparateRows()
    {
        var before = new[] { P(20, "chrome.exe", 0, 300), P(21, "chrome.exe", 0, 200) };
        var now = new[] { P(20, "chrome.exe", 1, 300), P(21, "chrome.exe", 2, 200) };
        var r = ProcessUsage.Compute(before, now, 2, 8);
        Assert.Equal([21L, 20L], r.TopCpu.Select(x => x.Pid));
        Assert.Equal([20L, 21L], r.TopMemory.Select(x => x.Pid));
        Assert.All(r.TopCpu, x => Assert.Equal("chrome.exe", x.Name));
    }

    [Fact]
    public void Compute_PidReusedByOtherProcess_TreatedAsNew()
    {
        var r = ProcessUsage.Compute([P(30, "old.exe", 500)], [P(30, "other.exe", 1)], 2, 8);
        Assert.Empty(r.TopCpu);
        Assert.Empty(r.TopMemory);
    }

    [Fact]
    public void Compute_ManyProcesses_KeepsTopFiveInOrder()
    {
        var before = Enumerable.Range(1, 8).Select(i => P(i, $"p{i}", 0, i * 10)).ToList();
        var now = Enumerable.Range(1, 8).Select(i => P(i, $"p{i}", i * 0.1, i * 10)).ToList();
        var r = ProcessUsage.Compute(before, now, 2, 8);
        Assert.Equal([8L, 7, 6, 5, 4], r.TopCpu.Select(x => x.Pid));
        Assert.Equal([8L, 7, 6, 5, 4], r.TopMemory.Select(x => x.Pid));
        Assert.Equal(80.0, r.TopMemory[0].Value);
    }

    [Fact]
    public void Compute_ZeroElapsed_IsEmpty()
    {
        Assert.Same(ProcessUsageResult.Empty, ProcessUsage.Compute([P(1, "a", 0)], [P(1, "a", 1)], 0, 8));
    }
}
