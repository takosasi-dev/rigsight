// オーバーレイの置き場所の計算(FR-75: 6つの基準の位置 + 端からのずれ)と、任意の色の入力の検査を確かめる。
using RigSight.App.Pages.Settings.Overlay;
using RigSight.App.Windows;
using RigSight.Core.Layout;
using RigSight.Core.Settings;

namespace RigSight.App.Tests.I;

public sealed class OverlayPlacementTests
{
    private static readonly RectD Work = new(100, 50, 1920, 1040);

    [Theory]
    [InlineData(OverlayPosition.TopLeft, 16, 16, 116, 66)]
    [InlineData(OverlayPosition.TopCenter, 16, 16, 960, 66)]       // 中央は横のずれを使わない
    [InlineData(OverlayPosition.TopRight, 16, 16, 1804, 66)]
    [InlineData(OverlayPosition.BottomLeft, 16, 16, 116, 874)]
    [InlineData(OverlayPosition.BottomCenter, 0, 0, 960, 890)]
    [InlineData(OverlayPosition.BottomRight, 500, 500, 1320, 390)]
    [InlineData(OverlayPosition.TopLeft, 0, 0, 100, 50)]           // ずれ 0 は作業領域の角ちょうど
    public void Anchor_Position_IsCornerPlusOffset(OverlayPosition position, int ox, int oy, int x, int y)
    {
        Assert.Equal((x, y), OverlayWindow.Anchor(position, Work, 200, 200, ox, oy));
    }

    [Theory]
    [InlineData("#1A2B3C", true)]
    [InlineData("#abcdef", true)]
    [InlineData("#1A2B3", false)]    // 1 文字足りない
    [InlineData("#1A2B3C4", false)]  // 1 文字多い
    [InlineData("1A2B3C0", false)]
    [InlineData("#GGGGGG", false)]
    [InlineData("", false)]
    public void IsHex_Text_AcceptsOnlyRrggbb(string text, bool expected)
    {
        Assert.Equal(expected, SettingsUi.IsHex(text));
    }
}
