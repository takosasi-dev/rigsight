// 履歴の「前の範囲に戻る」の覚え方(新しい順・上限で古い物を捨てる)と、短すぎる範囲の広げ方。
using RigSight.App.Pages.History;

namespace RigSight.App.Tests.History;

public sealed class RangeHistoryTests
{
    private static readonly DateTime T0 = new(2026, 10, 27, 11, 30, 0, DateTimeKind.Utc);

    private static RangeState State(int minutes) => new(RangeChoice.Custom, T0, T0.AddMinutes(minutes));

    [Fact]
    public void Pop_AfterPushes_NewestFirst()
    {
        var history = new RangeHistory();
        history.Push(new RangeState(RangeChoice.Hour1, T0, T0.AddHours(1)));
        history.Push(State(10));
        Assert.Equal(State(10), history.Pop());
        Assert.Equal(RangeChoice.Hour1, history.Pop()!.Choice);
        Assert.Null(history.Pop());
        Assert.Equal(0, history.Count);
    }

    [Theory]
    [InlineData(RangeHistory.Capacity, 1)]      // ちょうど上限: いちばん古い物も残る
    [InlineData(RangeHistory.Capacity + 1, 2)]  // 1 つ超える: いちばん古い物を捨てる
    public void Push_OverCapacity_DropsOldest(int pushes, int oldestKept)
    {
        var history = new RangeHistory();
        for (var i = 1; i <= pushes; i++)
        {
            history.Push(State(i));
        }
        Assert.Equal(RangeHistory.Capacity, history.Count);
        RangeState? last = null;
        while (history.Pop() is { } s)
        {
            last = s;
        }
        Assert.Equal(State(oldestKept), last);
    }

    [Fact]
    public void Clear_Pushed_Empty()
    {
        var history = new RangeHistory();
        history.Push(State(1));
        history.Clear();
        Assert.Null(history.Pop());
    }

    [Theory]
    [InlineData(30, 30)]   // ちょうど最短: そのまま
    [InlineData(29, 30)]   // 1 秒足りない: 広げる
    [InlineData(4, 30)]
    [InlineData(600, 600)]
    public void Widen_Span_AtLeastMin(int seconds, int expectedSeconds)
    {
        var (from, to) = RangeHistory.Widen(T0, T0.AddSeconds(seconds), RangeHistory.MinSpan);
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), to - from);
        // 真ん中は動かさない
        Assert.Equal(T0.AddSeconds(seconds / 2.0), from + (to - from) / 2);
    }
}
