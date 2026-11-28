// ValueFormat・UnitConvert・SeriesRules・Smoother の試験(AC-8・AC-9・AC-77・AC-78)。
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Tests.Format;

public sealed class ValueFormatTests
{
    // 9.3 の全行(単位・日本語・桁)
    [Theory]
    [InlineData(SensorKind.Temperature, "温度", "°C", 1)]
    [InlineData(SensorKind.Load, "使用率", "%", 1)]
    [InlineData(SensorKind.Clock, "クロック", "MHz", 0)]
    [InlineData(SensorKind.Voltage, "電圧", "V", 3)]
    [InlineData(SensorKind.Current, "電流", "A", 2)]
    [InlineData(SensorKind.Power, "電力", "W", 1)]
    [InlineData(SensorKind.Fan, "ファン", "RPM", 0)]
    [InlineData(SensorKind.Control, "制御", "%", 0)]
    [InlineData(SensorKind.Level, "レベル", "%", 1)]
    [InlineData(SensorKind.Data, "データ量", "GB", 2)]
    [InlineData(SensorKind.SmallData, "データ量", "MB", 0)]
    [InlineData(SensorKind.Throughput, "転送速度", "B/s", 1)]
    [InlineData(SensorKind.Frequency, "周波数", "Hz", 0)]
    [InlineData(SensorKind.Factor, "係数", "", 3)]
    [InlineData(SensorKind.TimeSpan, "時間", "", 0)]
    [InlineData(SensorKind.Other, "その他", "", 1)]
    public void Table_EveryKind_MatchesSpec(SensorKind kind, string label, string unit, int decimals)
    {
        Assert.Equal(label, ValueFormat.KindLabel(kind));
        Assert.Equal(unit, ValueFormat.Unit(kind));
        Assert.Equal(decimals, ValueFormat.Decimals(kind));
    }

    [Theory]
    [InlineData(SensorKind.Temperature, 63.25, "63.3 °C")]
    [InlineData(SensorKind.Load, 50, "50.0 %")]
    [InlineData(SensorKind.Clock, 4210.4, "4210 MHz")]
    [InlineData(SensorKind.Voltage, 0.9624, "0.962 V")]
    [InlineData(SensorKind.Current, 1.234, "1.23 A")]
    [InlineData(SensorKind.Power, 75.84, "75.8 W")]
    [InlineData(SensorKind.Fan, 1392.4, "1392 RPM")]
    [InlineData(SensorKind.Control, 48.4, "48 %")]
    [InlineData(SensorKind.Level, 97.25, "97.3 %")]
    [InlineData(SensorKind.Data, 24.1934, "24.19 GB")]
    [InlineData(SensorKind.SmallData, 1456.4, "1456 MB")]
    [InlineData(SensorKind.Frequency, 59.94, "60 Hz")]
    [InlineData(SensorKind.Factor, 1.23456, "1.235")]
    [InlineData(SensorKind.Other, 3.14159, "3.1")]
    public void FormatWithUnit_EveryKind_UsesTableDigitsAndUnit(SensorKind kind, double value, string expected) =>
        Assert.Equal(expected, ValueFormat.FormatWithUnit(kind, value));

    [Theory]
    [InlineData(1023, "1023.0 B/s")]   // 1024 の1つ手前は上げない
    [InlineData(1024, "1.0 KB/s")]     // ちょうど 1024 で上げる
    [InlineData(1536, "1.5 KB/s")]
    [InlineData(1048575, "1024.0 KB/s")]
    [InlineData(1048576, "1.0 MB/s")]
    [InlineData(716849152, "683.6 MB/s")]
    [InlineData(5e12, "4768371.6 MB/s")] // MB/s より上の単位は無い
    public void FormatWithUnit_Throughput_ConvertsAutomatically(double bytesPerSecond, string expected) =>
        Assert.Equal(expected, ValueFormat.FormatWithUnit(SensorKind.Throughput, bytesPerSecond));

    [Theory]
    [InlineData(0, "0:00:00")]
    [InlineData(59, "0:00:59")]
    [InlineData(3599, "0:59:59")]
    [InlineData(3600, "1:00:00")]
    [InlineData(90061, "25:01:01")]
    public void Format_TimeSpan_IsHoursMinutesSeconds(double seconds, string expected)
    {
        Assert.Equal(expected, ValueFormat.Format(SensorKind.TimeSpan, seconds));
        Assert.Equal(expected, ValueFormat.FormatWithUnit(SensorKind.TimeSpan, seconds));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Format_NoValue_IsDash(double? value)
    {
        foreach (var kind in Enum.GetValues<SensorKind>())
        {
            Assert.Equal("—", ValueFormat.Format(kind, value));
            Assert.Equal("—", ValueFormat.FormatWithUnit(kind, value));
        }
    }

    [Fact]
    public void Format_ZeroIsZeroNotNull_ShowsZero() =>
        Assert.Equal("0.0", ValueFormat.Format(SensorKind.Temperature, 0));

    [Fact]
    public void Format_SmallNegative_HasNoMinusZero() =>
        Assert.Equal("0.0", ValueFormat.Format(SensorKind.Load, -0.04));

    [Fact]
    public void Format_CommaDecimalCulture_StillUsesPeriod()
    {
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("1.5", ValueFormat.Format(SensorKind.Power, 1.5));
            Assert.Equal("1.5 KB/s", ValueFormat.FormatWithUnit(SensorKind.Throughput, 1536));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = saved;
        }
    }
}

public sealed class UnitConvertTests
{
    // AC-77 の4例
    [Theory]
    [InlineData(SensorKind.Clock, 4512, "GHz", 2, "4.51", "GHz")]
    [InlineData(SensorKind.SmallData, 6144, "GB", 1, "6.0", "GB")]
    [InlineData(SensorKind.Voltage, 1.212, "mV", 0, "1212", "mV")]
    [InlineData(SensorKind.Throughput, 12_500_000, "Mbps", 0, "100", "Mbps")]
    public void Format_Ac77Examples_Convert(SensorKind kind, double value, string unit, int decimals, string text, string unitText) =>
        Assert.Equal((text, unitText), UnitConvert.Format(kind, value, unit, decimals));

    [Theory]
    [InlineData(SensorKind.Data, 2, "MB", 0, "2048", "MB")]
    [InlineData(SensorKind.Data, 2048, "TB", 1, "2.0", "TB")]
    [InlineData(SensorKind.Throughput, 2048, "KB/s", 1, "2.0", "KB/s")]
    [InlineData(SensorKind.Throughput, 3145728, "MB/s", 1, "3.0", "MB/s")]
    [InlineData(SensorKind.Throughput, 3145728, "Auto", 2, "3.00", "MB/s")]
    [InlineData(SensorKind.Temperature, 63.25, "Auto", 0, "63", "°C")]   // Auto は呼び側の桁
    [InlineData(SensorKind.Clock, 4512, "Auto", 1, "4512.0", "MHz")]
    [InlineData(SensorKind.Temperature, 63.25, "GHz", 1, "63.3", "°C")]  // 選べない単位は Auto
    [InlineData(SensorKind.Clock, 4512, "GHz", 5, "4.51", "GHz")]        // 桁は 2 まで
    [InlineData(SensorKind.Clock, 4512, "GHz", -1, "5", "GHz")]          // 桁は 0 から
    public void Format_UnitAndDecimals_Apply(SensorKind kind, double value, string unit, int decimals, string text, string unitText) =>
        Assert.Equal((text, unitText), UnitConvert.Format(kind, value, unit, decimals));

    [Fact]
    public void Format_NoValue_IsDash() =>
        Assert.Equal(("—", ""), UnitConvert.Format(SensorKind.Clock, null, "GHz", 2));

    [Fact]
    public void Format_DoesNotChangeTheSourceValue()
    {
        var batch = new SampleBatch(DateTime.UnixEpoch, new Dictionary<SensorKey, double?> { [new("/x/0/clock/0")] = 4512 });
        _ = UnitConvert.Format(SensorKind.Clock, batch.Values[new("/x/0/clock/0")], "GHz", 2);
        Assert.Equal(4512, batch.Values[new("/x/0/clock/0")]);
    }

    [Theory]
    [InlineData(SensorKind.Temperature, new[] { "Auto" })]
    [InlineData(SensorKind.Load, new[] { "Auto" })]
    [InlineData(SensorKind.Clock, new[] { "Auto", "GHz" })]
    [InlineData(SensorKind.Power, new[] { "Auto" })]
    [InlineData(SensorKind.Fan, new[] { "Auto" })]
    [InlineData(SensorKind.Voltage, new[] { "Auto", "mV" })]
    [InlineData(SensorKind.Data, new[] { "Auto", "MB", "TB" })]
    [InlineData(SensorKind.SmallData, new[] { "Auto", "GB" })]
    [InlineData(SensorKind.Throughput, new[] { "Auto", "KB/s", "MB/s", "Mbps" })]
    public void UnitsFor_Kind_MatchesTable(SensorKind kind, string[] expected) =>
        Assert.Equal(expected, UnitConvert.UnitsFor(kind));
}

public sealed class SeriesRulesTests
{
    [Theory]
    [InlineData(7, SeriesAddResult.Ok)]
    [InlineData(8, SeriesAddResult.TooManySeries)]
    public void CanAdd_SeriesCount_NinthIsRefused(int existing, SeriesAddResult expected)
    {
        var current = Enumerable.Repeat(SensorKind.Temperature, existing).ToList();
        Assert.Equal(expected, SeriesRules.CanAdd(current, SensorKind.Temperature));
    }

    [Theory]
    [InlineData(new[] { SensorKind.Temperature }, SensorKind.Load, SeriesAddResult.Ok)]
    [InlineData(new[] { SensorKind.Temperature, SensorKind.Load }, SensorKind.Power, SeriesAddResult.TooManyUnits)]
    [InlineData(new[] { SensorKind.Temperature, SensorKind.Load }, SensorKind.Control, SeriesAddResult.Ok)] // % は同じ単位
    [InlineData(new[] { SensorKind.Temperature, SensorKind.Load }, SensorKind.Level, SeriesAddResult.Ok)]
    [InlineData(new[] { SensorKind.Data, SensorKind.Load }, SensorKind.SmallData, SeriesAddResult.TooManyUnits)] // GB と MB は別
    [InlineData(new[] { SensorKind.Temperature, SensorKind.Temperature }, SensorKind.Temperature, SeriesAddResult.Ok)]
    public void CanAdd_Units_ThirdUnitIsRefused(SensorKind[] current, SensorKind adding, SeriesAddResult expected) =>
        Assert.Equal(expected, SeriesRules.CanAdd(current, adding));

    [Theory]
    [InlineData(3, SeriesAddResult.Ok)]
    [InlineData(4, SeriesAddResult.TooManySeries)]
    public void CanAdd_CardLimitFour_FifthIsRefused(int existing, SeriesAddResult expected) =>
        Assert.Equal(expected, SeriesRules.CanAdd(Enumerable.Repeat(SensorKind.Load, existing).ToList(), SensorKind.Load, 4));

    [Fact]
    public void Message_Results_AreScreenTexts()
    {
        Assert.Equal("1つのグラフに出せるのは 8 本までです", SeriesRules.Message(SeriesAddResult.TooManySeries));
        Assert.Equal("単位が3種類になるため追加できません", SeriesRules.Message(SeriesAddResult.TooManyUnits));
        Assert.Null(SeriesRules.Message(SeriesAddResult.Ok));
    }
}

public sealed class SmootherTests
{
    private static readonly SensorKey Key = new("/intelcpu/0/temperature/10");

    [Fact]
    public void Push_Avg2sAt1000ms_SixtyThenEightyShowsSeventy()
    {
        // AC-78: 表示は 70、生の値(アラートが見る物)は 80 のまま
        var smoother = new Smoother(OverlaySmoothing.Avg2s, 1000);
        var raw = new Dictionary<SensorKey, double?> { [Key] = 60 };
        Assert.Equal(60, smoother.Push(Key, raw[Key]));
        raw[Key] = 80;
        Assert.Equal(70, smoother.Push(Key, raw[Key]));
        Assert.Equal(80, raw[Key]);
    }

    [Theory]
    [InlineData(OverlaySmoothing.None, 1000, 1)]
    [InlineData(OverlaySmoothing.Avg2s, 1000, 2)]
    [InlineData(OverlaySmoothing.Avg2s, 250, 8)]
    [InlineData(OverlaySmoothing.Avg2s, 5000, 1)]
    [InlineData(OverlaySmoothing.Avg5s, 1000, 5)]
    [InlineData(OverlaySmoothing.Avg5s, 2000, 2)]
    [InlineData(OverlaySmoothing.Avg5s, 5000, 1)]
    public void Window_ModeAndInterval_CountsSamples(OverlaySmoothing mode, int intervalMs, int expected) =>
        Assert.Equal(expected, new Smoother(mode, intervalMs).Window);

    [Fact]
    public void Push_OldValues_LeaveTheWindow()
    {
        var smoother = new Smoother(OverlaySmoothing.Avg2s, 1000);
        smoother.Push(Key, 10);
        smoother.Push(Key, 20);
        Assert.Equal(25, smoother.Push(Key, 30));
    }

    [Fact]
    public void Push_NoValueMixedIn_IsExcludedFromAverage()
    {
        // E-42
        var smoother = new Smoother(OverlaySmoothing.Avg5s, 1000);
        smoother.Push(Key, 60);
        smoother.Push(Key, null);
        Assert.Equal(70, smoother.Push(Key, 80));
    }

    [Fact]
    public void Push_AllNoValueInWindow_IsNull()
    {
        var smoother = new Smoother(OverlaySmoothing.Avg2s, 1000);
        smoother.Push(Key, 60);
        smoother.Push(Key, null);
        Assert.Null(smoother.Push(Key, double.NaN));
    }

    [Fact]
    public void Push_None_ReturnsRawValue()
    {
        var smoother = new Smoother(OverlaySmoothing.None, 1000);
        smoother.Push(Key, 60);
        Assert.Equal(80, smoother.Push(Key, 80));
    }
}
