// グラフの時刻の軸の計算: 書式の選び方、刻みの数と位置(ローカル時刻のきりのよい時刻)、ドラッグの位置から範囲。
using RigSight.App.Controls;

namespace RigSight.App.Tests.History;

public sealed class TimeAxisTests
{
    private static DateTime Local(int hour, int minute, int second = 0, int day = 27) =>
        new DateTime(2026, 10, day, hour, minute, second, DateTimeKind.Local).ToUniversalTime();

    [Theory]
    [InlineData(600, "HH:mm:ss")]       // ちょうど 10 分
    [InlineData(601, "HH:mm")]          // 10 分を 1 秒超える
    [InlineData(86400, "HH:mm")]        // ちょうど 24 時間
    [InlineData(86401, "M/d HH:mm")]    // 24 時間を 1 秒超える
    [InlineData(60, "HH:mm:ss")]
    [InlineData(604800, "M/d HH:mm")]
    public void FormatFor_Span_ChoosesByLength(int seconds, string expected)
    {
        Assert.Equal(expected, TimeAxis.FormatFor(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(1000, 60, 3)]  // 広い: 上限の 3
    [InlineData(300, 60, 1)]   // floor(300 / 84) = 3 → 1
    [InlineData(252, 60, 1)]   // ちょうど 3 個分
    [InlineData(251, 60, 0)]   // 1 px 足りない
    [InlineData(50, 60, 0)]
    public void MaxInterior_Width_FitsLabels(double plotWidth, double labelWidth, int expected)
    {
        Assert.Equal(expected, TimeAxis.MaxInterior(plotWidth, labelWidth));
    }

    [Fact]
    public void Ticks_OneHour_QuarterHours()
    {
        var ticks = TimeAxis.Ticks(Local(20, 30), Local(21, 30), 3, TimeSpan.FromMinutes(5));
        Assert.Equal([Local(20, 45), Local(21, 0), Local(21, 15)], ticks);
    }

    [Fact]
    public void Ticks_EdgesTooClose_Skipped()
    {
        // 20:31〜21:29 で端から 20 分は空ける。1 個なら 10 分ごとの刻みのうち 21:00 だけが残る
        var ticks = TimeAxis.Ticks(Local(20, 31), Local(21, 29), 1, TimeSpan.FromMinutes(20));
        Assert.Equal([Local(21, 0)], ticks);
    }

    [Fact]
    public void Ticks_NarrowMiddle_NotBunched()
    {
        // 端から 20 分を空けると、使えるのは 20:51〜21:09 の 18 分。全体の 58 分を 5 つに分けた 11.6 分より細かくしないので、
        // 5 分ごとに3つ寄り集めず、15 分ごとの 21:00 だけ
        var ticks = TimeAxis.Ticks(Local(20, 31), Local(21, 29), 3, TimeSpan.FromMinutes(20));
        Assert.Equal([Local(21, 0)], ticks);
    }

    [Theory]
    [InlineData(2, 72)]
    [InlineData(3, 70)]
    public void Ticks_FiveMinutes_OneSpreadTick(int max, int minGapSeconds)
    {
        // 20:31〜20:36: 1 分ごとの 20:33・20:34 に寄せず、2 分ごとの 20:34 だけ(撮影で寄り集まって見えた形)
        var ticks = TimeAxis.Ticks(Local(20, 31), Local(20, 36), max, TimeSpan.FromSeconds(minGapSeconds));
        Assert.Equal([Local(20, 34)], ticks);
    }

    [Fact]
    public void Ticks_NineMinutes_TwoMinuteSteps()
    {
        // 拡大した後の 20:31〜20:40(幅の広いグラフ): 2 分ごとの 20:34・20:36・20:38
        var ticks = TimeAxis.Ticks(Local(20, 31), Local(20, 40), 3, TimeSpan.FromSeconds(83));
        Assert.Equal([Local(20, 34), Local(20, 36), Local(20, 38)], ticks);
    }

    [Fact]
    public void Ticks_SevenDays_LocalMidnights()
    {
        var ticks = TimeAxis.Ticks(Local(21, 30, day: 20), Local(21, 30, day: 27), 3, TimeSpan.FromHours(12));
        Assert.InRange(ticks.Count, 1, 3);
        foreach (var t in ticks)
        {
            var local = t.ToLocalTime();
            Assert.Equal(TimeSpan.Zero, local.TimeOfDay);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Ticks_AnySpan_AtMostMax(int max)
    {
        foreach (var seconds in new[] { 60, 300, 600, 3600, 21600, 86400, 604800 })
        {
            var from = Local(20, 30, 7);
            var ticks = TimeAxis.Ticks(from, from.AddSeconds(seconds), max, TimeSpan.FromSeconds(seconds / 10.0));
            Assert.InRange(ticks.Count, 1, max);
            Assert.True(ticks.SequenceEqual(ticks.Order()));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Ticks_NoRoom_Empty(int max)
    {
        Assert.Empty(TimeAxis.Ticks(Local(20, 30), Local(21, 30), max, TimeSpan.Zero));
    }

    [Fact]
    public void Ticks_ReversedRange_Empty()
    {
        Assert.Empty(TimeAxis.Ticks(Local(21, 30), Local(20, 30), 3, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(100, 106, true)]   // ちょうど 6 px
    [InlineData(100, 105, false)]  // 1 px 足りない
    [InlineData(300, 100, true)]   // 右から左へ
    public void Selection_DragLength_MinPixels(double x0, double x1, bool selected)
    {
        var range = TimeAxis.Selection(x0, x1, 0, 600, Local(20, 30), Local(21, 30));
        Assert.Equal(selected, range is not null);
    }

    [Fact]
    public void Selection_InsidePlot_MapsToTimes()
    {
        // 幅 600 px で 1 時間: 1 px = 6 秒。左端 40 px
        var range = TimeAxis.Selection(340, 160, 40, 600, Local(20, 30), Local(21, 30));
        Assert.Equal((Local(20, 42), Local(21, 0)), range);
    }

    [Fact]
    public void Selection_OutsidePlot_Clamped()
    {
        var range = TimeAxis.Selection(-50, 900, 40, 600, Local(20, 30), Local(21, 30));
        Assert.Equal((Local(20, 30), Local(21, 30)), range);
    }
}
