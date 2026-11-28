// SessionComparer の試験(FR-66・FR-89): 値ごとの最大・平均と差(B - A)、片方にしか無い値、診断を並べる。
using RigSight.Core.Catalog;
using RigSight.Core.Sessions;

namespace RigSight.Core.Tests.Sessions;

public sealed class SessionComparerTests
{
    private static SessionRecord Rec(DiagCounts counts, params (string Ref, double Max, double Avg)[] values) => new()
    {
        Id = Guid.NewGuid(),
        Values = values.ToDictionary(v => v.Ref, v => new SessionValueStats(0, v.Max, v.Avg, 10)),
        DiagCounts = counts,
    };

    [Fact]
    public void Compare_TwoSessions_GivesDiffsInRoleOrder()
    {
        var a = Rec(DiagCounts.Empty, (RoleIds.GpuTemperature, 70, 60), (RoleIds.CpuTemperature, 80, 65), ("/x/0", 1, 1));
        var b = Rec(DiagCounts.Empty with { Samples = 120, GpuAtLeast95 = new(100, 120) }, (RoleIds.CpuTemperature, 75, 66.5), (RoleIds.GpuTemperature, 72, 58));
        var c = SessionComparer.Compare(a, b);

        Assert.Equal([RoleIds.CpuTemperature, RoleIds.GpuTemperature, "/x/0"], c.Values.Select(v => v.ValueRef));
        var cpu = c.Values[0];
        Assert.Equal((80.0, 75.0, -5.0, 65.0, 66.5, 1.5), (cpu.MaxA, cpu.MaxB, cpu.MaxDiff, cpu.AvgA, cpu.AvgB, cpu.AvgDiff));
        var onlyA = c.Values[2];
        Assert.Null(onlyA.MaxB);
        Assert.Null(onlyA.MaxDiff);

        Assert.True(c.DiagnosisA.TooShort);
        Assert.Equal([DiagnosisRule.GpuBound], c.DiagnosisB.HitRules);
    }
}
