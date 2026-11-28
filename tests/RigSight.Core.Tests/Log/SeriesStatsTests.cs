// 履歴の範囲の統計(最小・最大・平均・最大の時刻): NaN を飛ばす、同じ最大は最初の時刻、値が無ければ null。
using RigSight.Core.Log;

namespace RigSight.Core.Tests.Log;

public sealed class SeriesStatsTests
{
    private static readonly DateTime T0 = new(2026, 10, 27, 11, 30, 0, DateTimeKind.Utc);

    private static DateTime[] Times(int n) => [.. Enumerable.Range(0, n).Select(i => T0.AddSeconds(i))];

    [Fact]
    public void Of_Values_MinMaxMeanAndMaxTime()
    {
        var stats = SeriesStats.Of(Times(4), [60, 80, 70, 50]);
        Assert.NotNull(stats);
        Assert.Equal(50, stats.Min);
        Assert.Equal(80, stats.Max);
        Assert.Equal(65, stats.Mean);
        Assert.Equal(T0.AddSeconds(1), stats.MaxAtUtc);
        Assert.Equal(4, stats.Count);
    }

    [Fact]
    public void Of_NaNAndInfinity_Skipped()
    {
        var stats = SeriesStats.Of(Times(5), [double.NaN, 40, double.PositiveInfinity, 60, double.NaN]);
        Assert.NotNull(stats);
        Assert.Equal(40, stats.Min);
        Assert.Equal(60, stats.Max);
        Assert.Equal(50, stats.Mean);
        Assert.Equal(T0.AddSeconds(3), stats.MaxAtUtc);
        Assert.Equal(2, stats.Count);
    }

    [Fact]
    public void Of_SameMaxTwice_FirstTime()
    {
        var stats = SeriesStats.Of(Times(3), [90, 70, 90]);
        Assert.Equal(T0, stats!.MaxAtUtc);
    }

    [Fact]
    public void Of_OneValue_AllSame()
    {
        var stats = SeriesStats.Of(Times(2), [double.NaN, 55.5]);
        Assert.Equal((55.5, 55.5, 55.5, 1), (stats!.Min, stats.Max, stats.Mean, stats.Count));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Of_NoFiniteValue_Null(int n)
    {
        Assert.Null(SeriesStats.Of(Times(n), [.. Enumerable.Repeat(double.NaN, n)]));
    }

    [Fact]
    public void Of_LengthMismatch_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesStats.Of(Times(2), [1]));
    }
}
