// AlertEngine の試験: 仕様書 9.8 の状態機械の表を1行ずつ(AC-16)、通知の文面、色の帯(FR-61・FR-79・AC-59・AC-80)、9.18 の t。
using RigSight.Core.Alerts;
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using RigSight.Core.Tests.Sessions;

namespace RigSight.Core.Tests.Alerts;

public sealed class AlertEngineTests
{
    private static readonly DateTime T0 = new(2026, 10, 27, 4, 0, 0, DateTimeKind.Utc);

    private static (AlertEngine Engine, Machine Pc, AlertRule Rule) Setup(
        int sustain = 10, int cooldown = 300, Comparison comparison = Comparison.GreaterOrEqual, double threshold = 90, double clear = 85)
    {
        var pc = Machine.Create(8, Machine.GpuType.DesktopNvidia);
        var rule = new AlertRule
        {
            Enabled = true, Sensor = RoleIds.CpuTemperature, Comparison = comparison,
            Threshold = threshold, Clear = clear, SustainSeconds = sustain, CooldownSeconds = cooldown,
        };
        var engine = new AlertEngine();
        engine.Configure([rule], pc.Directory);
        return (engine, pc, rule);
    }

    private static IReadOnlyList<AlertFiring> At(AlertEngine e, Machine pc, double seconds, double? v)
    {
        pc.Values[pc.CpuTemperature] = v;
        return e.Evaluate(pc.Batch(T0.AddSeconds(seconds)));
    }

    /// <summary>
    /// steps は「秒:値」を空白で区切った物(値の「-」は値なし)。expect はその取得の後の表示の状態
    /// (N 正常・P 継続待ち・F 発報中・V 値なし)と、発報したら「!」(通知する)か「~」(通知しない)。
    /// </summary>
    [Theory]
    [InlineData("正常で満たす→継続待ち", 10, 300, "0:91", "P")]
    [InlineData("正常で満たさない→正常", 10, 300, "0:89.9", "N")]
    [InlineData("継続待ちで満たさない→正常", 10, 300, "0:91 1:80", "P N")]
    [InlineData("継続待ちが9秒では発報しない", 10, 300, "0:91 9:91", "P P")]
    [InlineData("継続待ちがちょうど10秒で発報(初回は cooldown がたったとみなす)", 10, 300, "0:91 9:91 10:91", "P P F!")]
    [InlineData("cooldown の内なら発報中に移るが通知しない", 10, 300, "0:91 10:91 11:80 21:80 22:91 32:91", "P F! F N P F~")]
    [InlineData("cooldown の1秒手前は通知しない", 10, 300, "0:91 10:91 11:80 21:80 299:91 309:91", "P F! F N P F~")]
    [InlineData("cooldown ちょうどで通知する", 10, 300, "0:91 10:91 11:80 21:80 300:91 310:91", "P F! F N P F!")]
    [InlineData("cooldown 0 なら毎回通知", 0, 0, "0:91 1:80 2:91", "F! N F!")]
    [InlineData("発報中で解除値ちょうどが10秒続いたら正常", 10, 300, "0:91 10:91 11:85 20:85 21:85", "P F! F F N")]
    [InlineData("発報中で解除値を満たさないと解除の継続を消す", 10, 300, "0:91 10:91 11:80 15:86 16:80 25:80 26:80", "P F! F F F F N")]
    [InlineData("継続待ちで値なし→正常(はさんで継続とみなさない)", 10, 300, "0:91 1:- 2:91 11:91 12:91", "P N P P F!")]
    [InlineData("発報中で値なし→発報中のまま解除の継続を消す", 10, 300, "0:91 10:91 11:80 12:- 13:80 22:80 23:80", "P F! F F F F N")]
    [InlineData("値なしが59秒では表示は元のまま", 10, 300, "0:- 59:-", "N N")]
    [InlineData("値なしがちょうど60秒で表示が値なし", 10, 300, "0:- 60:-", "N V")]
    [InlineData("発報中の値なし60秒で表示が値なし、値が戻れば発報中", 10, 300, "0:91 10:91 11:- 70:- 71:- 72:91", "P F! F F V F")]
    [InlineData("sustain 0 はその1回で発報し、その1回で解除", 0, 300, "0:91 1:85", "F! N")]
    [InlineData("しきい値ちょうどで満たす", 0, 300, "0:90", "F!")]
    public void Evaluate_StateTableRow_FollowsSpec(string row, int sustain, int cooldown, string steps, string expect)
    {
        var (engine, pc, rule) = Setup(sustain, cooldown);
        var tokens = steps.Split(' ');
        var expected = expect.Split(' ');
        Assert.Equal(tokens.Length, expected.Length);
        for (var i = 0; i < tokens.Length; i++)
        {
            var parts = tokens[i].Split(':');
            double? v = parts[1] == "-" ? null : double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            var firings = At(engine, pc, double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), v);

            var state = Assert.Single(engine.Statuses).State;
            var want = expected[i][0] switch
            {
                'N' => AlertState.Normal,
                'P' => AlertState.Pending,
                'F' => AlertState.Firing,
                _ => AlertState.NoValue,
            };
            Assert.True(want == state, $"{row}: {i + 1} 回目の状態が {state}(期待 {want})");
            var mark = expected[i].Length > 1 ? expected[i][1] : ' ';
            if (mark == ' ')
            {
                Assert.True(firings.Count == 0, $"{row}: {i + 1} 回目で発報した");
            }
            else
            {
                var f = Assert.Single(firings);
                Assert.Equal(rule.Id, f.RuleId);
                Assert.True((mark == '!') == f.Notify, $"{row}: {i + 1} 回目の通知が {f.Notify}");
            }
        }
    }

    [Fact]
    public void Evaluate_LastFired_UpdatedOnlyWhenNotified()
    {
        var (engine, pc, _) = Setup(sustain: 0, cooldown: 300);
        At(engine, pc, 0, 91);
        At(engine, pc, 1, 80);
        At(engine, pc, 2, 91);
        Assert.Equal(T0, engine.Statuses[0].LastFiredUtc);
    }

    [Fact]
    public void Evaluate_LessOrEqualRule_FiresBelowAndClearsAbove()
    {
        var (engine, pc, _) = Setup(sustain: 0, comparison: Comparison.LessOrEqual, threshold: 20, clear: 25);
        Assert.Empty(At(engine, pc, 0, 20.1));
        Assert.Single(At(engine, pc, 1, 20));
        At(engine, pc, 2, 24.9);
        Assert.Equal(AlertState.Firing, engine.Statuses[0].State);
        At(engine, pc, 3, 25);
        Assert.Equal(AlertState.Normal, engine.Statuses[0].State);
    }

    [Fact]
    public void Configure_SensorNotInDirectory_IsSensorMissingAndNotEvaluated()
    {
        var (engine, pc, rule) = Setup(sustain: 0);
        rule.Sensor = "/intelcpu/0/temperature/999";
        engine.Configure([rule], pc.Directory);
        Assert.Empty(At(engine, pc, 0, 99));
        Assert.Equal(AlertState.SensorMissing, engine.Statuses[0].State);
        Assert.False(engine.AnyFiring);
    }

    [Fact]
    public void Configure_SensorBackAfterRescan_StartsFromNormal()
    {
        var (engine, pc, rule) = Setup(sustain: 10);
        At(engine, pc, 0, 91);
        Assert.Equal(AlertState.Pending, engine.Statuses[0].State);

        // 再スキャンで CPU が消えた一覧
        var without = new StubDirectory([.. pc.Directory.Sensors.Where(s => s.Key != pc.CpuTemperature)]);
        engine.Configure([rule], without);
        Assert.Equal(AlertState.SensorMissing, engine.Statuses[0].State);
        Assert.Empty(At(engine, pc, 5, 91));

        // 戻った: 0 秒からの継続は引き継がず、正常から数え直す
        engine.Configure([rule], pc.Directory);
        Assert.Equal(AlertState.Normal, engine.Statuses[0].State);
        Assert.Empty(At(engine, pc, 20, 91));
        Assert.Equal(AlertState.Pending, engine.Statuses[0].State);
        Assert.Single(At(engine, pc, 30, 91));
    }

    [Fact]
    public void Configure_SameId_KeepsState()
    {
        var (engine, pc, rule) = Setup(sustain: 10);
        At(engine, pc, 0, 91);
        var copy = new AlertRule
        {
            Id = rule.Id, Enabled = true, Sensor = rule.Sensor, Threshold = 90, Clear = 85, SustainSeconds = 10, CooldownSeconds = 300,
        };
        engine.Configure([copy], pc.Directory);
        Assert.Single(At(engine, pc, 10, 91));
    }

    [Fact]
    public void Configure_DisabledRule_IsDisabledWithoutBands()
    {
        var (engine, pc, rule) = Setup(sustain: 0);
        rule.Enabled = false;
        engine.Configure([rule], pc.Directory);
        Assert.Empty(At(engine, pc, 0, 99));
        Assert.Equal(AlertState.Disabled, engine.Statuses[0].State);
        Assert.Empty(engine.Bands);
        Assert.Equal(AlertLevel.None, engine.LevelFor(pc.CpuTemperature, 99));
    }

    [Fact]
    public void Evaluate_DuplicateRules_BothEvaluated()
    {
        // E-15: 同じセンサー・同じ条件のルールを2つ作っても許す
        var (engine, pc, rule) = Setup(sustain: 0);
        var twin = new AlertRule { Enabled = true, Sensor = rule.Sensor, Threshold = 90, Clear = 85, SustainSeconds = 0 };
        engine.Configure([rule, twin], pc.Directory);
        Assert.Equal(2, At(engine, pc, 0, 91).Count);
        Assert.Equal(2, engine.Bands[pc.CpuTemperature].Count);
    }

    [Fact]
    public void Evaluate_Firing_BuildsSpecText()
    {
        var (engine, pc, _) = Setup(sustain: 10);
        At(engine, pc, 0, 91);
        var f = Assert.Single(At(engine, pc, 10, 91.24));
        Assert.Equal("RigSight アラート", f.Title);
        Assert.Equal("CPU Package が 90.0°C 以上の状態が 10 秒続いています(現在 91.2°C)", f.Body);
        Assert.True(engine.AnyFiring);
    }

    [Fact]
    public void Evaluate_ClockLessOrEqual_UsesIntegerMhzAndBelowWord()
    {
        var pc = Machine.Create(8, Machine.GpuType.DesktopNvidia);
        var clock = new SensorKey("/intelcpu/0/clock/1");
        pc.Directory.Aliases[clock] = "コア1";
        var rule = new AlertRule { Enabled = true, Sensor = clock.Identifier, Comparison = Comparison.LessOrEqual, Threshold = 1000, Clear = 1100, SustainSeconds = 0 };
        var engine = new AlertEngine();
        engine.Configure([rule], pc.Directory);
        pc.Values[clock] = 799.6;
        var f = Assert.Single(engine.Evaluate(pc.Batch(T0)));
        Assert.Equal("コア1 が 1000MHz 以下の状態が 0 秒続いています(現在 800MHz)", f.Body);
    }

    [Theory]
    [InlineData(84.9, AlertLevel.None)]
    [InlineData(85, AlertLevel.Amber)]
    [InlineData(87, AlertLevel.Amber)]
    [InlineData(89.9, AlertLevel.Amber)]
    [InlineData(90, AlertLevel.Red)]
    [InlineData(91, AlertLevel.Red)]
    public void LevelFor_GreaterOrEqual90Clear85_MatchesAc80(double value, AlertLevel expected)
    {
        var (engine, pc, _) = Setup();
        Assert.Equal(expected, engine.LevelFor(pc.CpuTemperature, value));
        var band = Assert.Single(engine.Bands[pc.CpuTemperature]);
        Assert.Equal((Comparison.GreaterOrEqual, 90.0, 85.0), (band.Comparison, band.Threshold, band.Clear));
    }

    [Theory]
    [InlineData(25.1, AlertLevel.None)]
    [InlineData(25, AlertLevel.Amber)]
    [InlineData(20.1, AlertLevel.Amber)]
    [InlineData(20, AlertLevel.Red)]
    public void LevelFor_LessOrEqual_IsReversed(double value, AlertLevel expected)
    {
        var (engine, pc, _) = Setup(comparison: Comparison.LessOrEqual, threshold: 20, clear: 25);
        Assert.Equal(expected, engine.LevelFor(pc.CpuTemperature, value));
    }

    [Fact]
    public void LevelFor_NoValueOrNoRule_IsNone()
    {
        var (engine, pc, _) = Setup();
        Assert.Equal(AlertLevel.None, engine.LevelFor(pc.CpuTemperature, null));
        Assert.Equal(AlertLevel.None, engine.LevelFor(pc.CpuTotal, 99));
    }

    [Theory]
    [InlineData(90, true)]
    [InlineData(89.9, false)]
    public void Hot_EnabledTemperatureRuleAtThreshold_IsTrue(double value, bool expected)
    {
        // 継続秒数に関係なく、しきい値以上の取得なら t(9.18)
        var (engine, pc, _) = Setup(sustain: 600);
        At(engine, pc, 0, value);
        Assert.Equal(expected, engine.Hot);
    }

    [Fact]
    public void Hot_LoadRuleOrDisabledOrLessOrEqual_IsFalse()
    {
        var pc = Machine.Create(8, Machine.GpuType.DesktopNvidia);
        var engine = new AlertEngine();
        engine.Configure(
        [
            new AlertRule { Enabled = true, Sensor = RoleIds.CpuLoad, Threshold = 10, Clear = 5 },
            new AlertRule { Enabled = false, Sensor = RoleIds.CpuTemperature, Threshold = 10, Clear = 5 },
            new AlertRule { Enabled = true, Sensor = RoleIds.CpuTemperature, Comparison = Comparison.LessOrEqual, Threshold = 99, Clear = 100 },
        ], pc.Directory);
        pc.Values[pc.CpuTotal] = 90;
        pc.Values[pc.CpuTemperature] = 60;
        engine.Evaluate(pc.Batch(T0));
        Assert.False(engine.Hot);
    }

    [Theory]
    [InlineData(SensorKind.Temperature, 65.04, "65.0°C")]
    [InlineData(SensorKind.Load, 7, "7.0%")]
    [InlineData(SensorKind.Clock, 4512.4, "4512MHz")]
    [InlineData(SensorKind.Voltage, 1.2125, "1.213V")]
    [InlineData(SensorKind.Power, 75.8, "75.8W")]
    [InlineData(SensorKind.Fan, 1392, "1392RPM")]
    [InlineData(SensorKind.Data, 24.186, "24.19GB")]
    [InlineData(SensorKind.SmallData, 1456, "1456MB")]
    [InlineData(SensorKind.Throughput, 2048, "2.0KB/s")]
    [InlineData(SensorKind.Factor, 1.5, "1.500")]
    [InlineData(SensorKind.TimeSpan, 3725, "1:02:05")]
    [InlineData(SensorKind.Other, 3.14159, "3.1")]
    public void Value_KindDigits_FollowSection93(SensorKind kind, double value, string expected)
    {
        Assert.Equal(expected, AlertText.Value(value, kind));
    }
}
