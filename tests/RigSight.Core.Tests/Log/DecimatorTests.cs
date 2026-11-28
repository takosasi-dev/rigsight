// Decimator の試験: 区間ごとに最小と最大が残り、点の数が区間 × 2 以下になり、NaN の切れ目が残る。
using RigSight.Core.Log;

namespace RigSight.Core.Tests.Log;

public sealed class DecimatorTests
{
    private static readonly DateTime T0 = new(2026, 10, 27, 0, 0, 0, DateTimeKind.Utc);

    private static (DateTime[] Times, double[] Values) Series(int n, Func<int, double> value) =>
        ([.. Enumerable.Range(0, n).Select(i => T0.AddSeconds(i * 5))], [.. Enumerable.Range(0, n).Select(value)]);

    [Theory]
    [InlineData(200, 100, 200)]
    [InlineData(201, 100, -1)]
    public void Decimate_FewPoints_ReturnedAsIs(int n, int buckets, int expectedSame)
    {
        var (t, v) = Series(n, i => i);
        var (ot, ov) = Decimator.Decimate(t, v, buckets);
        if (expectedSame > 0)
        {
            Assert.Same(t, ot);
            Assert.Same(v, ov);
        }
        else
        {
            Assert.True(ot.Length <= buckets * 2);
        }
    }

    [Fact]
    public void Decimate_ManyPoints_KeepsMinAndMaxOfEachBucket()
    {
        var (t, v) = Series(120_960, i => Math.Sin(i / 500.0) * 50 + (i == 77_777 ? 1000 : 0) - (i == 33_333 ? 1000 : 0));
        var (ot, ov) = Decimator.Decimate(t, v, 1000);
        Assert.True(ov.Length <= 2000, $"{ov.Length}");
        Assert.Equal(v.Max(), ov.Max());
        Assert.Equal(v.Min(), ov.Min());
        Assert.True(ot.Zip(ot.Skip(1)).All(p => p.First <= p.Second));
    }

    [Fact]
    public void Decimate_NaNBreaks_ArePreserved()
    {
        var (t, v) = Series(10_000, i => i is 2_000 or 7_000 ? double.NaN : i % 10);
        var (_, ov) = Decimator.Decimate(t, v, 100);
        Assert.Equal(2, ov.Count(double.IsNaN));
        Assert.False(double.IsNaN(ov[0]));
        Assert.False(double.IsNaN(ov[^1]));
    }
}
