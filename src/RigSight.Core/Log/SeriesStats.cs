// 履歴の範囲の1つの値の最小・最大・平均と、最大になった時刻。間引く前の値から出す。
// NaN(線の切れ目・値なし)と無限大は数えない。値が1つも無ければ null。
namespace RigSight.Core.Log;

/// <param name="MaxAtUtc">最大になった最初の時刻。</param>
/// <param name="Count">数えた点の数。</param>
public sealed record SeriesStats(double Min, double Max, double Mean, DateTime MaxAtUtc, int Count)
{
    public static SeriesStats? Of(DateTime[] timesUtc, double[] values)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(timesUtc.Length, values.Length);
        double min = double.PositiveInfinity, max = double.NegativeInfinity, sum = 0;
        var maxAt = default(DateTime);
        var count = 0;
        for (var i = 0; i < values.Length; i++)
        {
            var v = values[i];
            if (!double.IsFinite(v))
            {
                continue;
            }
            count++;
            sum += v;
            min = Math.Min(min, v);
            if (v > max)
            {
                max = v;
                maxAt = timesUtc[i];
            }
        }
        return count == 0 ? null : new SeriesStats(min, max, sum / count, maxAt, count);
    }
}
