// 履歴のグラフを画面の幅に合わせて間引く(NFR-5)。時間を等しい幅の区間に分け、区間ごとに最小と最大の点を残す。
// NaN(線の切れ目・値なし)は消さずに残し、切れ目の前後の点を同じ区間でまとめない。
namespace RigSight.Core.Log;

public static class Decimator
{
    /// <summary>点が buckets × 2 以下ならそのまま返す。時刻は古い順の前提(戻る所には NaN が入っている)。</summary>
    public static (DateTime[] Times, double[] Values) Decimate(DateTime[] times, double[] values, int buckets)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(buckets, 1);
        ArgumentOutOfRangeException.ThrowIfNotEqual(times.Length, values.Length);
        if (times.Length <= buckets * 2L)
        {
            return (times, values);
        }
        long minTicks = long.MaxValue, maxTicks = long.MinValue;
        foreach (var t in times)
        {
            minTicks = Math.Min(minTicks, t.Ticks);
            maxTicks = Math.Max(maxTicks, t.Ticks);
        }
        var width = Math.Max(1.0, (maxTicks - minTicks + 1) / (double)buckets);

        var outTimes = new List<DateTime>(buckets * 2 + 16);
        var outValues = new List<double>(buckets * 2 + 16);
        var bucket = -1;
        int lo = -1, hi = -1; // 今の区間・今の線の最小と最大の位置

        void FlushBucket()
        {
            if (lo < 0)
            {
                return;
            }
            var (a, b) = lo <= hi ? (lo, hi) : (hi, lo);
            outTimes.Add(times[a]);
            outValues.Add(values[a]);
            if (b != a)
            {
                outTimes.Add(times[b]);
                outValues.Add(values[b]);
            }
            lo = hi = -1;
        }

        for (var i = 0; i < times.Length; i++)
        {
            var v = values[i];
            if (double.IsNaN(v))
            {
                FlushBucket();
                if (outValues.Count == 0 || !double.IsNaN(outValues[^1]))
                {
                    outTimes.Add(times[i]);
                    outValues.Add(double.NaN);
                }
                continue;
            }
            var b = (int)Math.Min(buckets - 1, (times[i].Ticks - minTicks) / width);
            if (b != bucket)
            {
                FlushBucket();
                bucket = b;
            }
            if (lo < 0)
            {
                lo = hi = i;
                continue;
            }
            if (v < values[lo])
            {
                lo = i;
            }
            if (v > values[hi])
            {
                hi = i;
            }
        }
        FlushBucket();
        return ([.. outTimes], [.. outValues]);
    }
}
