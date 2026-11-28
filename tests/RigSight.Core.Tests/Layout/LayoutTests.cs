// GaugeScale と Placement の試験(AC-58・AC-20)。
using RigSight.Core.Layout;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Tests.Layout;

public sealed class GaugeScaleTests
{
    private static readonly GaugeSpec Temp = GaugeScale.Default(SensorKind.Temperature)!;

    [Theory]
    [InlineData(65, 0)]
    [InlineData(20, -135)]
    [InlineData(110, 135)]
    [InlineData(130, 135)]   // 範囲の外は端で止める
    [InlineData(0, -135)]
    [InlineData(109, 132)]
    public void Angle_Range20To110_MatchesAc58(double value, double expected) =>
        Assert.Equal(expected, GaugeScale.Angle(Temp, value), 6);

    [Theory]
    [InlineData(SensorKind.Temperature, 20, 110, 10, 5, 6, 5, 1)]
    [InlineData(SensorKind.Load, 0, 100, 10, 5, 2.5, 10, 2)]
    [InlineData(SensorKind.Control, 0, 100, 10, 5, 2.5, 10, 2)]
    [InlineData(SensorKind.Level, 0, 100, 10, 5, 2.5, 10, 2)]
    [InlineData(SensorKind.Clock, 0, 6000, 1000, 500, 0.06, 500, 100)]
    [InlineData(SensorKind.Power, 0, 300, 50, 25, 0.5, 50, 10)]
    [InlineData(SensorKind.Fan, 0, 3000, 500, 250, 0.05, 500, 100)]
    public void Default_TableRows_MatchSpec(SensorKind kind, double min, double max, double dialMajor, double dialMinor,
        double px, double tapeMajor, double tapeMinor) =>
        Assert.Equal(new GaugeSpec(min, max, dialMajor, dialMinor, px, tapeMajor, tapeMinor), GaugeScale.Default(kind));

    [Theory]
    [InlineData(SensorKind.Voltage)]
    [InlineData(SensorKind.Current)]
    [InlineData(SensorKind.Data)]
    [InlineData(SensorKind.Throughput)]
    [InlineData(SensorKind.Other)]
    public void Default_KindWithoutRange_IsNullSoBigNumberIsUsed(SensorKind kind)
    {
        Assert.Null(GaugeScale.Default(kind));
        Assert.Null(GaugeScale.For(kind, new GaugeRange { Min = 0, Max = 2 }));
    }

    [Theory]
    [InlineData(10, 20, true)]
    [InlineData(10, 10, false)]   // min = max は保存しない
    [InlineData(10, 9, false)]
    [InlineData(double.NaN, 9, false)]
    public void IsValidRange_MinBelowMax_Only(double min, double max, bool expected) =>
        Assert.Equal(expected, GaugeScale.IsValidRange(min, max));

    [Fact]
    public void For_InvalidOrMissingOrDefaultRange_UsesDefault()
    {
        Assert.Same(Temp, GaugeScale.For(SensorKind.Temperature, null));
        Assert.Same(Temp, GaugeScale.For(SensorKind.Temperature, new GaugeRange { Min = 50, Max = 50 }));
        Assert.Same(Temp, GaugeScale.For(SensorKind.Temperature, new GaugeRange { Min = 20, Max = 110 }));
    }

    [Fact]
    public void For_CustomRange_UsesFormula()
    {
        var spec = GaugeScale.For(SensorKind.Temperature, new GaugeRange { Min = 30, Max = 100 })!;
        // 範囲 70 → 70 ÷ 10 = 7 → 近いのは 5(10 ではない)
        Assert.Equal(new GaugeSpec(30, 100, 5, 1, 156 / (70 * 0.3), 5, 1), spec);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1.49, 1)]
    [InlineData(1.5, 2)]       // 中間は大きい方
    [InlineData(3, 2)]
    [InlineData(3.5, 5)]
    [InlineData(7, 5)]
    [InlineData(7.5, 10)]
    [InlineData(9, 10)]
    [InlineData(600, 500)]
    [InlineData(0.03, 0.02)]
    public void NiceStep_Raw_RoundsToNearest125(double raw, double expected) =>
        Assert.Equal(expected, GaugeScale.NiceStep(raw), 9);

    [Fact]
    public void DialTicks_Temperature_MajorEvery10MinorEvery5()
    {
        var ticks = GaugeScale.DialTicks(Temp);
        Assert.Equal(19, ticks.Count);
        Assert.Equal(new GaugeTick(20, true), ticks[0]);
        Assert.Equal(new GaugeTick(25, false), ticks[1]);
        Assert.Equal(new GaugeTick(110, true), ticks[^1]);
        Assert.Equal(10, ticks.Count(t => t.Major));
    }

    [Fact]
    public void TapeTicks_Value65_CenteredWithSpecSpacing()
    {
        // 6 px/℃、高さ 60 px → 中央 ±5 ℃ が見える
        var ticks = GaugeScale.TapeTicks(Temp, 65, 60);
        Assert.Equal([60.0, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70], ticks.Select(t => t.Value));
        Assert.Equal(0, ticks.Single(t => t.Value == 65).OffsetPx, 9);
        Assert.Equal(30, ticks.Single(t => t.Value == 70).OffsetPx, 9);
        Assert.Equal(-6, ticks.Single(t => t.Value == 64).OffsetPx, 9);
        Assert.Equal([60.0, 65, 70], ticks.Where(t => t.Major).Select(t => t.Value));
    }

    [Fact]
    public void TapeTicks_ValueAboveRange_StopsAtEnd()
    {
        var ticks = GaugeScale.TapeTicks(Temp, 130, 60);
        Assert.Equal(110, ticks[^1].Value);
        Assert.Equal(0, ticks[^1].OffsetPx, 9);
        Assert.Equal(105, ticks[0].Value);
    }

    [Fact]
    public void TapeTicks_ClockFractionalPx_NoDrift()
    {
        var clock = GaugeScale.Default(SensorKind.Clock)!;
        var ticks = GaugeScale.TapeTicks(clock, 3000, 156);
        Assert.All(ticks, t => Assert.Equal(0, t.Value % 100, 9));
        Assert.Contains(ticks, t => t is { Value: 3000, Major: true });
        Assert.Contains(ticks, t => t is { Value: 3100, Major: false });
    }
}

public sealed class PlacementTests
{
    private static readonly MonitorArea Primary = new(new RectD(0, 0, 1920, 1040), true);
    private static readonly MonitorArea Left = new(new RectD(-1280, 0, 1280, 984), false);
    private static readonly MonitorArea[] Two = [Left, Primary];

    [Fact]
    public void Mini_OffEveryMonitor_GoesToPrimaryTopRight()
    {
        // AC-20
        var rect = Placement.Mini(5000, 5000, 200, 120, Two);
        Assert.Equal(new RectD(1720, 0, 200, 120), rect);
    }

    [Fact]
    public void Mini_NotRemembered_GoesToPrimaryTopRight() =>
        Assert.Equal(new RectD(1720, 0, 200, 120), Placement.Mini(null, 100, 200, 120, Two));

    [Fact]
    public void Mini_OnSecondMonitor_StaysThere() =>
        Assert.Equal(new RectD(-600, 300, 200, 120), Placement.Mini(-600, 300, 200, 120, Two));

    [Theory]
    [InlineData(1920, 0, false)]    // 右の辺に接するだけ
    [InlineData(1919, 0, true)]     // 1 px 重なる
    [InlineData(-1480, 0, false)]   // 左のモニタの左の辺に接するだけ
    [InlineData(100, 1040, false)]  // 作業領域の下の辺(タスクバー)に接するだけ
    [InlineData(100, 1039, true)]
    public void IsVisible_EdgesAndOnePixel_Decide(double x, double y, bool expected) =>
        Assert.Equal(expected, Placement.IsVisible(new RectD(x, y, 200, 120), Two));

    [Fact]
    public void MainWindow_Invisible_GoesToPrimaryCenter() =>
        Assert.Equal(new RectD(320, 90, 1280, 860), Placement.MainWindow(-9000, 0, 1280, 860, Two));

    [Fact]
    public void MainWindow_Visible_Stays() =>
        Assert.Equal(new RectD(10, 20, 1280, 860), Placement.MainWindow(10, 20, 1280, 860, Two));

    [Fact]
    public void Mini_NoPrimaryFlag_UsesFirstMonitor()
    {
        MonitorArea[] monitors = [Left with { IsPrimary = false }, Primary with { IsPrimary = false }];
        Assert.Equal(new RectD(-200, 0, 200, 120), Placement.Mini(null, null, 200, 120, monitors));
    }

    [Fact]
    public void Mini_PrimaryWithOffset_UsesItsWorkArea()
    {
        MonitorArea[] monitors = [new(new RectD(1920, 40, 2560, 1400), true), Primary with { IsPrimary = false }];
        Assert.Equal(new RectD(4280, 40, 200, 120), Placement.Mini(null, null, 200, 120, monitors));
    }
}
