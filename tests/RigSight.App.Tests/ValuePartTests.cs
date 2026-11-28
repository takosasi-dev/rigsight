// 値の表示部品の計算を確かめる: 針の角度(画面設計書 AC-G5)、部品の選び方(FR-60)、テープの数字を隠す範囲(AC-G6)と変化の向き。
// WPF の要素を作るテストは STA のスレッドで走らせる(Application は作らない)。
using System.Windows;
using System.Windows.Automation;
using RigSight.App.Controls;
using RigSight.App.Themes;

namespace RigSight.App.Tests;

public sealed class ValuePartTests
{
    [Theory]
    [InlineData(20, -135)]   // 最小
    [InlineData(65, 0)]      // 中央
    [InlineData(110, 135)]   // 最大
    [InlineData(130, 135)]   // 範囲の上の外
    [InlineData(10, -135)]   // 範囲の下の外
    [InlineData(21, -132)]   // 最小の1つ上
    [InlineData(109, 132)]   // 最大の1つ下
    public void RoundDialAngleFor_Range20To110_MatchesAcG5(double value, double expected)
    {
        Assert.Equal(expected, RoundDial.AngleFor(value, 20, 110), 6);
    }

    [Theory]
    [InlineData(0, 100, 50, 0)]
    [InlineData(0, 100, 0, -135)]
    [InlineData(0, 100, 100, 135)]
    [InlineData(100, 100, 50, -135)] // 範囲が無い
    public void RoundDialAngleFor_OtherRanges_ClampsAndCenters(double min, double max, double value, double expected)
    {
        Assert.Equal(expected, RoundDial.AngleFor(value, min, max), 6);
    }

    [Fact]
    public void RoundDialAngleFor_NaN_ReturnsMin()
    {
        Assert.Equal(-135, RoundDial.AngleFor(double.NaN, 20, 110));
    }

    public static TheoryData<ValueDisplayKind> Kinds() =>
        [ValueDisplayKind.BigNumber, ValueDisplayKind.ArcGauge, ValueDisplayKind.RoundDial, ValueDisplayKind.Tape];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ValueDisplayKindFor_NoGauge_IsBigNumber(ValueDisplayKind skin)
    {
        Assert.Equal(ValueDisplayKind.BigNumber, ValueDisplay.KindFor(skin, null));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ValueDisplayKindFor_WithGauge_FollowsSkin(ValueDisplayKind skin)
    {
        Assert.Equal(skin, ValueDisplay.KindFor(skin, new GaugeSpec(20, 110, 10, 5, 6, [])));
    }

    [Theory]
    [InlineData(110, 110)]
    [InlineData(110, 20)]
    public void ValueDisplayKindFor_EmptyRange_IsBigNumber(double min, double max)
    {
        Assert.Equal(ValueDisplayKind.BigNumber, ValueDisplay.KindFor(ValueDisplayKind.RoundDial, new GaugeSpec(min, max, 10, 5, 6, [])));
    }

    // 中央の枠は y 63〜93。上下 18 px(45〜111)にかかる数字は出さない
    [Theory]
    [InlineData(30, 44, false)]  // 下端が 45 の1つ手前
    [InlineData(31, 45.5, true)] // 下端が 45 を越える
    [InlineData(111, 125, false)] // 上端がちょうど 111
    [InlineData(110, 124, true)]  // 上端が 111 の1つ手前
    [InlineData(71, 85, true)]    // 枠の中
    public void TapeIsLabelHidden_NearCenterBox_HidesWithin18(double top, double bottom, bool hidden)
    {
        Assert.Equal(hidden, Tape.IsLabelHidden(top, bottom));
    }

    [Theory]
    [InlineData(new[] { 60.0, 61.0 }, 6, 18)]          // 1 °C 上がる × 6 px × 3
    [InlineData(new[] { 61.0, 60.0 }, 6, -18)]         // 下がる
    [InlineData(new[] { 60.0, 60.1 }, 6, 0)]           // 1.8 px は 3 px 未満で描かない
    [InlineData(new[] { 60.0, 60.2 }, 2.5, 0)]         // 1.5 px
    [InlineData(new[] { 60.0 }, 6, 0)]                 // 1回だけ
    public void TapeTrendLength_RecentValues_ScalesByPxTimes3(double[] recent, double px, double expected)
    {
        Assert.Equal(expected, Tape.TrendLength(recent, px), 6);
    }

    [Fact]
    public void Tape_MoreThan11Values_KeepsLast11()
    {
        Sta.Run(() =>
        {
            var tape = new Tape();
            for (var i = 0; i < 20; i++)
            {
                tape.Value = i;
            }
            tape.Value = null;
            Assert.Equal(11, tape.Recent.Count);
            Assert.Equal(9, tape.Recent.First());
            Assert.Equal(19, tape.Recent.Last());
        });
    }

    [Fact]
    public void ValueDisplay_LabelValueUnit_SetsAutomationName()
    {
        Sta.Run(() =>
        {
            var d = new ValueDisplay { Label = "CPU 温度", ValueText = "65.2", Unit = "°C" };
            Assert.Equal("CPU 温度 65.2 °C", AutomationProperties.GetName(d));
            d.ValueText = "";
            Assert.Equal("CPU 温度 — °C", AutomationProperties.GetName(d));
        });
    }

    [Theory]
    [InlineData(ValueDisplayKind.RoundDial, typeof(RoundDial))]
    [InlineData(ValueDisplayKind.Tape, typeof(Tape))]
    [InlineData(ValueDisplayKind.ArcGauge, typeof(ArcGauge))]
    [InlineData(ValueDisplayKind.BigNumber, typeof(BigNumber))]
    public void ValueDisplay_SkinDisplay_CreatesMatchingChild(ValueDisplayKind kind, Type expected)
    {
        Sta.Run(() =>
        {
            var d = new ValueDisplay { Gauge = new GaugeSpec(0, 100, 10, 5, 2.5, []), Value = 42, ValueText = "42" };
            d.Resources["Skin.Display"] = kind;
            d.Measure(new Size(400, 400));
            Assert.Equal(kind, d.CurrentKind);
            var child = System.Windows.Media.VisualTreeHelper.GetChild(d, 0);
            Assert.IsType(expected, child);
            Assert.Equal("42", ((ValuePart)child).ValueText);
            // 子は親の資源(要素の下だけに当てたスキン)を引ける
            Assert.Equal(kind, ((FrameworkElement)child).TryFindResource("Skin.Display"));
        });
    }

    [Theory]
    [InlineData(6, "pill", 999)]
    [InlineData(4, "pill", 999)]
    [InlineData(2, "pill", 2)]
    [InlineData(0, "pill", 0)]
    [InlineData(6, "4", 10)]
    [InlineData(6, "-3", 3)]
    [InlineData(2, "-3", 1)]
    [InlineData(0, "4", 0)]
    public void CornerRadiusDerive_SkinRadius_Derives(double radius, string parameter, double expected)
    {
        Assert.Equal(expected, SkinRadiusConverter.Derive(radius, parameter));
    }
}
