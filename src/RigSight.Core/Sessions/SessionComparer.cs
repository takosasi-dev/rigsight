// 2つのセッションを並べて比べる(FR-66・FR-89)。値ごとに両方の最大・平均と差(B - A)、診断は保存した計数から出し直して並べる。
// 値の並びは役割の表(9.4)の順。片方にしか無い値は、無い側と差を null にする。
using RigSight.Core.Catalog;

namespace RigSight.Core.Sessions;

public sealed record SessionValueDiff(
    string ValueRef,
    double? MaxA, double? MaxB, double? MaxDiff,
    double? AvgA, double? AvgB, double? AvgDiff);

public sealed record SessionComparison(
    SessionRecord A, SessionRecord B,
    IReadOnlyList<SessionValueDiff> Values,
    DiagnosisResult DiagnosisA, DiagnosisResult DiagnosisB);

public static class SessionComparer
{
    public static SessionComparison Compare(SessionRecord a, SessionRecord b)
    {
        var order = Roles.All.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var refs = a.Values.Keys.Union(b.Values.Keys, StringComparer.Ordinal)
            .OrderBy(k => order.GetValueOrDefault(k, int.MaxValue))
            .ThenBy(k => k, StringComparer.Ordinal);
        var values = refs.Select(k =>
        {
            var x = a.Values.GetValueOrDefault(k);
            var y = b.Values.GetValueOrDefault(k);
            return new SessionValueDiff(k, x?.Max, y?.Max, y?.Max - x?.Max, x?.Avg, y?.Avg, y?.Avg - x?.Avg);
        }).ToList();
        return new SessionComparison(a, b, values, Diagnosis.Evaluate(a.DiagCounts), Diagnosis.Evaluate(b.DiagCounts));
    }
}
