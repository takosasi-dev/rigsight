// 履歴のグラフのキー操作: キーの意味と、左右・拡大・縮小の次の範囲(最短・最長・今の時刻の端)。
using System.Windows.Input;
using RigSight.App.Pages.History;

namespace RigSight.App.Tests.History;

public sealed class ChartKeysTests
{
    private static readonly DateTime Now = new(2026, 10, 27, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Max = TimeSpan.FromDays(7);

    [Theory]
    [InlineData(Key.Left, ChartKeyAction.PanLeft)]
    [InlineData(Key.Right, ChartKeyAction.PanRight)]
    [InlineData(Key.OemPlus, ChartKeyAction.ZoomIn)]
    [InlineData(Key.Add, ChartKeyAction.ZoomIn)]
    [InlineData(Key.OemMinus, ChartKeyAction.ZoomOut)]
    [InlineData(Key.Subtract, ChartKeyAction.ZoomOut)]
    [InlineData(Key.Up, ChartKeyAction.None)]
    [InlineData(Key.Escape, ChartKeyAction.None)]
    public void ActionOf_Key_MapsToAction(Key key, ChartKeyAction expected) => Assert.Equal(expected, ChartKeys.ActionOf(key));

    [Fact]
    public void Next_PanLeft_MovesQuarterEarlier()
    {
        var next = ChartKeys.Next(ChartKeyAction.PanLeft, Now.AddMinutes(-60), Now, Now, Max);
        Assert.Equal((Now.AddMinutes(-75), Now.AddMinutes(-15)), next);
    }

    [Theory]
    [InlineData(-60, 0, null, null)]      // 右の端がちょうど今: 動かない
    [InlineData(-61, -1, -60, 0)]         // 1 分手前: 今で止まる(長さは保つ)
    [InlineData(-120, -60, -105, -45)]    // 余裕あり: 4 分の 1 動く
    public void Next_PanRight_StopsAtNow(int fromMin, int toMin, int? expFrom, int? expTo)
    {
        var next = ChartKeys.Next(ChartKeyAction.PanRight, Now.AddMinutes(fromMin), Now.AddMinutes(toMin), Now, Max);
        Assert.Equal(expFrom is null ? null : (Now.AddMinutes(expFrom.Value), Now.AddMinutes(expTo!.Value)), next);
    }

    [Theory]
    [InlineData(60, 30)]   // 半分にする
    [InlineData(31, 30)]   // 最短の手前: 最短まで
    [InlineData(30, null)] // ちょうど最短: もう縮めない
    public void Next_ZoomIn_HalvesDownToMinSpan(int spanSeconds, int? expSeconds)
    {
        var to = Now.AddHours(-1);
        var from = to.AddSeconds(-spanSeconds);
        var next = ChartKeys.Next(ChartKeyAction.ZoomIn, from, to, Now, Max);
        if (expSeconds is null)
        {
            Assert.Null(next);
            return;
        }
        Assert.NotNull(next);
        Assert.Equal(TimeSpan.FromSeconds(expSeconds.Value), next.Value.ToUtc - next.Value.FromUtc);
        Assert.Equal(from + (to - from) / 2, next.Value.FromUtc + (next.Value.ToUtc - next.Value.FromUtc) / 2); // 真ん中を保つ
    }

    [Theory]
    [InlineData(24 * 60, 48 * 60)]          // 倍にする
    [InlineData(7 * 24 * 60 - 1, 7 * 24 * 60)] // 最長の手前: 最長まで
    [InlineData(7 * 24 * 60, null)]          // ちょうど最長: もう広げない
    public void Next_ZoomOut_DoublesUpToMax(int spanMinutes, int? expMinutes)
    {
        var to = Now.AddDays(-10);
        var from = to.AddMinutes(-spanMinutes);
        var next = ChartKeys.Next(ChartKeyAction.ZoomOut, from, to, Now, Max);
        if (expMinutes is null)
        {
            Assert.Null(next);
            return;
        }
        Assert.Equal(TimeSpan.FromMinutes(expMinutes.Value), next!.Value.ToUtc - next.Value.FromUtc);
    }

    [Fact]
    public void Next_ZoomOutNearNow_KeepsRightEdgeAtNow()
    {
        var next = ChartKeys.Next(ChartKeyAction.ZoomOut, Now.AddHours(-1), Now, Now, Max);
        Assert.Equal((Now.AddHours(-2), Now), next);
    }

    [Fact]
    public void Next_EmptyRange_ReturnsNull() =>
        Assert.Null(ChartKeys.Next(ChartKeyAction.ZoomIn, Now, Now, Now, Max));
}
