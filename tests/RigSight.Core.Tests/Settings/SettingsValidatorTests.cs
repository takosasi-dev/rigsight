// SettingsValidator の読み込みの検査と画面用の判定(9.8・9.12・9.14・9.17・E-24、AC-17・AC-18・AC-52・AC-76)。
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Tests.Settings;

public sealed class SettingsValidatorTests
{
    private static AppSettings Normalized(Action<AppSettings> arrange, out IReadOnlyList<string> warnings)
    {
        var s = new AppSettings();
        arrange(s);
        warnings = SettingsValidator.Normalize(s);
        return s;
    }

    [Fact]
    public void Normalize_NewSettings_FillsDefaultsWithoutWarnings()
    {
        var s = Normalized(_ => { }, out var w);

        Assert.Empty(w);
        Assert.Equal(5, s.Dashboard.Cards.Count);
        Assert.Single(s.Overlay.Presets);
        Assert.Empty(SettingsValidator.Normalize(s));
    }

    // ---- 間隔と数値の範囲 ----

    [Theory]
    [InlineData(250, 250)]
    [InlineData(5000, 5000)]
    [InlineData(300, 1000)]
    [InlineData(0, 1000)]
    public void Normalize_SamplingInterval_OnlyAllowedValues(int value, int expected)
    {
        var s = Normalized(x => x.Sampling.IntervalMs = value, out _);
        Assert.Equal(expected, s.Sampling.IntervalMs);
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(60, 60)]
    [InlineData(7, 5)]
    [InlineData(120, 5)]
    public void Normalize_LogInterval_OnlyAllowedValues(int value, int expected)
    {
        var s = Normalized(x => x.Log.IntervalSeconds = value, out _);
        Assert.Equal(expected, s.Log.IntervalSeconds);
    }

    [Theory]
    [InlineData(500, 500)]
    [InlineData(1500, 2000)]
    public void Normalize_BatteryInterval_OnlyAllowedValues(int value, int expected)
    {
        var s = Normalized(x => x.Power.BatteryIntervalMs = value, out _);
        Assert.Equal(expected, s.Power.BatteryIntervalMs);
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(49, 50)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    public void Normalize_AutoSessionStartLoad_ClampedTo50To100(int value, int expected)
    {
        var s = Normalized(x => x.AutoSession.StartLoadPct = value, out _);
        Assert.Equal(expected, s.AutoSession.StartLoadPct);
    }

    [Theory]
    [InlineData(29, 30)]
    [InlineData(30, 30)]
    [InlineData(600, 600)]
    [InlineData(601, 600)]
    public void Normalize_AutoSessionSeconds_ClampedTo30To600(int value, int expected)
    {
        var s = Normalized(x => { x.AutoSession.StartSeconds = value; x.AutoSession.EndSeconds = value; }, out _);
        Assert.Equal(expected, s.AutoSession.StartSeconds);
        Assert.Equal(expected, s.AutoSession.EndSeconds);
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(51, 50)]
    [InlineData(-1, 0)]
    public void Normalize_AutoSessionEndLoad_ClampedTo0To50(int value, int expected)
    {
        var s = Normalized(x => x.AutoSession.EndLoadPct = value, out _);
        Assert.Equal(expected, s.AutoSession.EndLoadPct);
    }

    [Theory]
    [InlineData(4, 20, 5, 20)]
    [InlineData(5, 19, 5, 20)]
    [InlineData(120, 100, 120, 100)]
    [InlineData(121, 101, 120, 100)]
    public void Normalize_IdleAlert_ClampedToRanges(int idle, int load, int expectedIdle, int expectedLoad)
    {
        var s = Normalized(x => { x.IdleAlert.IdleMinutes = idle; x.IdleAlert.LoadPct = load; }, out _);
        Assert.Equal(expectedIdle, s.IdleAlert.IdleMinutes);
        Assert.Equal(expectedLoad, s.IdleAlert.LoadPct);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0.01, 0.01)]
    [InlineData(0.0, 0.01)]
    [InlineData(1000.0, 1000.0)]
    [InlineData(1000.5, 1000.0)]
    public void Normalize_PricePerKwh_ClampedOrNull(double? value, double? expected)
    {
        var s = Normalized(x => x.Energy.PricePerKwh = value, out _);
        Assert.Equal(expected, s.Energy.PricePerKwh);
    }

    [Theory]
    [InlineData(0.5, 0.5)]
    [InlineData(0.49, 0.5)]
    [InlineData(1.0, 1.0)]
    [InlineData(1.01, 1.0)]
    public void Normalize_MiniOpacity_ClampedTo50To100Percent(double value, double expected)
    {
        var s = Normalized(x => x.Mini.Opacity = value, out _);
        Assert.Equal(expected, s.Mini.Opacity);
    }

    [Theory]
    [InlineData(8, 8)]
    [InlineData(9, 8)]
    public void Normalize_MiniSensors_KeepsUpTo8(int count, int expected)
    {
        var s = Normalized(x => x.Mini.Sensors = [.. Enumerable.Range(0, count).Select(i => $"/a/0/load/{i}")], out _);
        Assert.Equal(expected, s.Mini.Sensors.Count);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 30)]
    public void Normalize_RetentionDays_NegativeBackToDefault(int value, int expected)
    {
        var s = Normalized(x => x.Log.RetentionDays = value, out _);
        Assert.Equal(expected, s.Log.RetentionDays);
    }

    [Fact]
    public void Normalize_ModeOnNonFluentSkin_IsNotRewritten()
    {
        var s = Normalized(x => { x.Skin = SkinId.Nixie; x.Mode = SkinMode.Light; }, out var w);

        Assert.Empty(w);
        Assert.Equal(SkinMode.Light, s.Mode);
        Assert.Equal(SkinMode.Dark, SettingsValidator.EffectiveMode(s.Skin, s.Mode));
        Assert.Equal(SkinMode.Light, SettingsValidator.EffectiveMode(SkinId.Minimal, SkinMode.Light));
    }

    // ---- 別名・代表センサー(E-24) ----

    [Theory]
    [InlineData(32, true)]
    [InlineData(33, false)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void Normalize_AliasLength_Over32IsDropped(int length, bool kept)
    {
        var s = Normalized(x => x.Aliases["/intelcpu/0/temperature/0"] = new string('あ', length), out _);
        Assert.Equal(kept, s.Aliases.ContainsKey("/intelcpu/0/temperature/0"));
    }

    [Fact]
    public void Normalize_AliasWithControlChar_IsDropped()
    {
        var s = Normalized(x => x.Aliases["/a/0/load/0"] = "CPU\t温度", out var w);
        Assert.Empty(s.Aliases);
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_RepresentativeWithUnknownRole_IsDropped()
    {
        var s = Normalized(x =>
        {
            x.Representatives["Cpu.Temperature"] = "/intelcpu/0/temperature/0";
            x.Representatives["Cpu.Voltage"] = "/intelcpu/0/voltage/0";
        }, out _);
        Assert.Equal(["Cpu.Temperature"], s.Representatives.Keys);
    }

    // ---- アラートのルール(9.8、AC-17・AC-18) ----

    [Theory]
    [InlineData(SensorKind.Temperature, Comparison.GreaterOrEqual, 90, 85)]
    [InlineData(SensorKind.Temperature, Comparison.LessOrEqual, 10, 15)]
    [InlineData(SensorKind.Load, Comparison.GreaterOrEqual, 80, 76)]
    [InlineData(SensorKind.Load, Comparison.LessOrEqual, 20, 21)]
    [InlineData(SensorKind.Power, Comparison.GreaterOrEqual, 200, 190)]
    [InlineData(SensorKind.Load, Comparison.GreaterOrEqual, 0, -5)]
    [InlineData(SensorKind.Voltage, Comparison.LessOrEqual, -1, 4)]
    public void DefaultClear_KindAndComparison_FollowsTable(SensorKind kind, Comparison comparison, double threshold, double expected)
    {
        var clear = SettingsDefaults.DefaultClear(kind, comparison, threshold);

        Assert.Equal(expected, clear, 9);
        Assert.True(SettingsValidator.IsClearValid(comparison, threshold, clear));
    }

    [Theory]
    [InlineData(Comparison.GreaterOrEqual, 90, 89.9, true)]
    [InlineData(Comparison.GreaterOrEqual, 90, 90, false)]
    [InlineData(Comparison.GreaterOrEqual, 90, 95, false)]
    [InlineData(Comparison.LessOrEqual, 10, 10.1, true)]
    [InlineData(Comparison.LessOrEqual, 10, 10, false)]
    [InlineData(Comparison.LessOrEqual, 10, 5, false)]
    public void IsClearValid_DirectionOfComparison_RejectsContradiction(Comparison comparison, double threshold, double clear, bool expected)
    {
        Assert.Equal(expected, SettingsValidator.IsClearValid(comparison, threshold, clear));
        var rule = new AlertRule { Sensor = RoleIds.CpuTemperature, Comparison = comparison, Threshold = threshold, Clear = clear };
        Assert.Equal(expected, SettingsValidator.IsRuleValid(rule));
    }

    [Fact]
    public void Normalize_RuleWithContradictoryClear_GetsDefaultClear()
    {
        var s = Normalized(x => x.Alerts = [new AlertRule { Sensor = RoleIds.CpuTemperature, Threshold = 90, Clear = 95 }], out var w);

        Assert.Equal(85, s.Alerts[0].Clear);
        Assert.Single(w);
    }

    [Theory]
    [InlineData(600, 600, 3600, 3600)]
    [InlineData(601, 600, 3601, 3600)]
    [InlineData(-1, 0, -1, 0)]
    public void Normalize_RuleSeconds_Clamped(int sustain, int expectedSustain, int cooldown, int expectedCooldown)
    {
        var s = Normalized(x => x.Alerts = [new AlertRule { Sensor = "/a/0/load/0", Threshold = 50, Clear = 40, SustainSeconds = sustain, CooldownSeconds = cooldown }], out _);
        Assert.Equal(expectedSustain, s.Alerts[0].SustainSeconds);
        Assert.Equal(expectedCooldown, s.Alerts[0].CooldownSeconds);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("Cpu.Voltage", false)]
    [InlineData(RoleIds.StorageDrives, false)]
    [InlineData(RoleIds.StorageFirstTemperature, true)]
    [InlineData("rigsight:Cpu.Clock", true)]
    [InlineData("rigsight:Cpu.Temperature", false)]
    [InlineData("/intelcpu/0/temperature/0", true)]
    public void Normalize_RuleSensor_InvalidRefDropsRule(string sensor, bool kept)
    {
        var s = Normalized(x => x.Alerts = [new AlertRule { Sensor = sensor, Threshold = 50, Clear = 40 }], out _);
        Assert.Equal(kept ? 1 : 0, s.Alerts.Count);
    }

    [Fact]
    public void Normalize_33Rules_KeepsFirst32()
    {
        var s = Normalized(x => x.Alerts = [.. Enumerable.Range(0, 33).Select(i => new AlertRule { Sensor = RoleIds.CpuLoad, Threshold = 50 + i, Clear = 40 })], out var w);

        Assert.Equal(32, s.Alerts.Count);
        Assert.Equal(81, s.Alerts[^1].Threshold);
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_DuplicateRuleIds_SecondGetsNewId()
    {
        var id = Guid.NewGuid();
        var s = Normalized(x => x.Alerts =
        [
            new AlertRule { Id = id, Sensor = RoleIds.CpuLoad, Threshold = 50, Clear = 40 },
            new AlertRule { Id = id, Sensor = RoleIds.CpuLoad, Threshold = 50, Clear = 40 },
        ], out _);

        Assert.Equal(2, s.Alerts.Count);
        Assert.Equal(id, s.Alerts[0].Id);
        Assert.NotEqual(id, s.Alerts[1].Id);
    }

    [Theory]
    [InlineData(31, true)]
    [InlineData(32, false)]
    public void CanAddRule_Count_Limit32(int count, bool expected) => Assert.Equal(expected, SettingsValidator.CanAddRule(count));

    // ---- カード(9.14、AC-52) ----

    private static DashboardCard Custom(string? id = null) => new()
    {
        Id = id ?? SettingsDefaults.NewCardId(), Kind = CardKind.Custom, Title = "自分の", Form = CardForm.Number,
        Big = [RoleIds.CpuLoad],
    };

    private static List<DashboardCard> CardsWith(Action<DashboardCard> changeCpu)
    {
        var cards = SettingsDefaults.Cards();
        changeCpu(cards[0]);
        return cards;
    }

    private static DashboardCard NormalizedCpu(Action<DashboardCard> changeCpu, out IReadOnlyList<string> w) =>
        Normalized(x => x.Dashboard.Cards = CardsWith(changeCpu), out w).Dashboard.Cards.Single(c => c.Id == "cpu");

    [Fact]
    public void Normalize_BigThreeValues_CardBackToInitial()
    {
        var cpu = NormalizedCpu(c => c.Big = [RoleIds.CpuTemperature, RoleIds.CpuLoad, RoleIds.CpuPower], out var w);
        Assert.Equal([RoleIds.CpuTemperature, RoleIds.CpuLoad], cpu.Big);
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_FiveSeries_CardBackToInitial()
    {
        var cpu = NormalizedCpu(c => c.Series = [RoleIds.CpuTemperature, RoleIds.CpuLoad, RoleIds.CpuMaxCoreLoad, "/a/0/load/1", "/a/0/load/2"], out _);
        Assert.Equal([RoleIds.CpuTemperature, RoleIds.CpuLoad], cpu.Series);
    }

    [Fact]
    public void Normalize_FourSeries_IsKept()
    {
        var series = new List<string> { RoleIds.CpuTemperature, RoleIds.CpuLoad, RoleIds.CpuMaxCoreLoad, "/a/0/load/1" };
        var cpu = NormalizedCpu(c => c.Series = [.. series], out var w);
        Assert.Equal(series, cpu.Series);
        Assert.Empty(w);
    }

    [Fact]
    public void Normalize_SeriesThreeUnits_CardBackToInitial()
    {
        var cpu = NormalizedCpu(c => c.Series = [RoleIds.CpuTemperature, RoleIds.CpuLoad, RoleIds.CpuPower], out _);
        Assert.Equal([RoleIds.CpuTemperature, RoleIds.CpuLoad], cpu.Series);
    }

    [Fact]
    public void SeriesUnitCount_LoadAndPercentKinds_CountAsOneUnitAndSensorKeysNotCounted()
    {
        Assert.Equal(1, SettingsValidator.SeriesUnitCount([RoleIds.CpuLoad, RoleIds.GpuLoad, RoleIds.MemoryLoad, "/a/0/temperature/0"]));
        Assert.Equal(2, SettingsValidator.SeriesUnitCount([RoleIds.CpuTemperature, RoleIds.CpuLoad, "/a/0/power/0"]));
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(300, true)]
    [InlineData(600, true)]
    [InlineData(120, false)]
    public void Normalize_RangeSeconds_OnlyAllowed(int seconds, bool kept)
    {
        var cpu = NormalizedCpu(c => { c.RangeSeconds = seconds; c.Small = [RoleIds.CpuPower]; }, out _);
        Assert.Equal(kept ? seconds : 60, cpu.RangeSeconds);
        Assert.Equal(kept ? new List<string> { RoleIds.CpuPower } : [RoleIds.CpuPower, RoleIds.CpuClock], cpu.Small);
    }

    [Fact]
    public void Normalize_DuplicateId_LaterCardDropped()
    {
        var s = Normalized(x =>
        {
            x.Dashboard.Cards = SettingsDefaults.Cards();
            var dup = SettingsDefaults.Card(CardKind.Cpu);
            dup.Form = CardForm.Number;
            dup.Series = [];
            x.Dashboard.Cards.Add(dup);
        }, out var w);

        Assert.Equal(5, s.Dashboard.Cards.Count);
        Assert.Equal(CardForm.Graph, s.Dashboard.Cards[0].Form);
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_ThirteenCards_LastNonRegionalDropped()
    {
        var customs = Enumerable.Range(0, 8).Select(_ => Custom()).ToList();
        var s = Normalized(x => x.Dashboard.Cards = [.. SettingsDefaults.Cards(), .. customs], out var w);

        Assert.Equal(12, s.Dashboard.Cards.Count);
        Assert.Equal(customs.Take(7).Select(c => c.Id), s.Dashboard.Cards.Skip(5).Select(c => c.Id));
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_TwelveCards_AllKept()
    {
        var s = Normalized(x => x.Dashboard.Cards = [.. SettingsDefaults.Cards(), .. Enumerable.Range(0, 7).Select(_ => Custom())], out var w);
        Assert.Equal(12, s.Dashboard.Cards.Count);
        Assert.Empty(w);
    }

    [Fact]
    public void Normalize_RegionalCardMissing_AppendedAtEnd()
    {
        var custom = Custom();
        var s = Normalized(x =>
        {
            x.Dashboard.Cards = SettingsDefaults.Cards();
            x.Dashboard.Cards.RemoveAt(1);
            x.Dashboard.Cards.Insert(0, custom);
        }, out var w);

        Assert.Equal([custom.Id, "cpu", "memory", "storage", "motherboard", "gpu"], s.Dashboard.Cards.Select(c => c.Id));
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_TwelveCardsWithRegionalMissing_RegionalKeptAndCustomDropped()
    {
        var cards = SettingsDefaults.Cards();
        cards.RemoveAt(4);
        cards.AddRange(Enumerable.Range(0, 8).Select(_ => Custom()));
        var s = Normalized(x => x.Dashboard.Cards = cards, out _);

        Assert.Equal(12, s.Dashboard.Cards.Count);
        Assert.Contains(s.Dashboard.Cards, c => c.Id == "motherboard");
    }

    [Fact]
    public void Normalize_ProcessesAndEnergyTwice_SecondOfEachDropped()
    {
        DashboardCard Special(CardKind k) => new() { Id = SettingsDefaults.NewCardId(), Kind = k, Form = CardForm.Number };
        var s = Normalized(x => x.Dashboard.Cards =
            [.. SettingsDefaults.Cards(), Special(CardKind.Processes), Special(CardKind.Energy), Special(CardKind.Processes), Special(CardKind.Energy)], out var w);

        Assert.Equal(1, s.Dashboard.Cards.Count(c => c.Kind == CardKind.Processes));
        Assert.Equal(1, s.Dashboard.Cards.Count(c => c.Kind == CardKind.Energy));
        Assert.Equal(2, w.Count);
    }

    [Fact]
    public void Normalize_EnergyCardWithValues_Dropped()
    {
        var s = Normalized(x => x.Dashboard.Cards = [.. SettingsDefaults.Cards(), new DashboardCard { Id = "custom-x", Kind = CardKind.Energy, Big = [RoleIds.CpuPower] }], out _);
        Assert.DoesNotContain(s.Dashboard.Cards, c => c.Kind == CardKind.Energy);
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(21, false)]
    [InlineData(0, false)]
    public void Normalize_CustomTitleLength_1To20(int length, bool kept)
    {
        var card = Custom();
        card.Title = new string('a', length);
        var s = Normalized(x => x.Dashboard.Cards = [.. SettingsDefaults.Cards(), card], out _);
        Assert.Equal(kept, s.Dashboard.Cards.Any(c => c.Id == card.Id));
    }

    [Fact]
    public void Normalize_CustomCardIdNotGuid_Dropped()
    {
        var s = Normalized(x => x.Dashboard.Cards = [.. SettingsDefaults.Cards(), Custom("custom-abc")], out _);
        Assert.Equal(5, s.Dashboard.Cards.Count);
    }

    [Fact]
    public void Normalize_RegionalIdWithOtherKind_BackToInitial()
    {
        var cpu = NormalizedCpu(c => c.Kind = CardKind.Gpu, out _);
        Assert.Equal(CardKind.Cpu, cpu.Kind);
    }

    [Fact]
    public void Normalize_UnknownRoleInBig_OnlyThatValueDropped()
    {
        var cpu = NormalizedCpu(c => c.Big = [RoleIds.CpuTemperature, "Cpu.Voltage"], out var w);
        Assert.Equal([RoleIds.CpuTemperature], cpu.Big);
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_SensorKeyNotOnThisPc_IsKept()
    {
        var cpu = NormalizedCpu(c => c.Small = ["/amdcpu/0/power/0"], out var w);
        Assert.Equal(["/amdcpu/0/power/0"], cpu.Small);
        Assert.Empty(w);
    }

    [Theory]
    [InlineData(20, 110, true)]
    [InlineData(20, 20.001, true)]
    [InlineData(20, 20, false)]
    [InlineData(30, 20, false)]
    public void Normalize_GaugeRange_MinNotBelowMaxDropped(double min, double max, bool kept)
    {
        var cpu = NormalizedCpu(c => c.GaugeRanges = new() { [RoleIds.CpuTemperature] = new GaugeRange { Min = min, Max = max } }, out _);
        Assert.Equal(kept, cpu.GaugeRanges!.ContainsKey(RoleIds.CpuTemperature));
        Assert.Equal(kept, SettingsValidator.IsGaugeRangeValid(new GaugeRange { Min = min, Max = max }));
    }

    [Fact]
    public void Normalize_MotherboardTemperatureUnassigned_CountsAsOneValue()
    {
        var s = Normalized(x => x.Dashboard.Cards = SettingsDefaults.Cards(), out var w);
        Assert.Empty(w);
        Assert.True(SettingsValidator.IsCardValid(s.Dashboard.Cards[4]));
    }

    [Theory]
    [InlineData(CardKind.Custom, 11, true)]
    [InlineData(CardKind.Custom, 12, false)]
    [InlineData(CardKind.Energy, 5, true)]
    [InlineData(CardKind.Cpu, 5, false)]
    public void CanAddCard_KindAndCount_Limits(CardKind kind, int count, bool expected)
    {
        var cards = SettingsDefaults.Cards();
        cards.AddRange(Enumerable.Range(0, count - 5).Select(_ => Custom()));
        Assert.Equal(expected, SettingsValidator.CanAddCard(cards, kind));
    }

    [Fact]
    public void CanAddCard_SecondProcesses_Refused()
    {
        var cards = SettingsDefaults.Cards();
        cards.Add(new DashboardCard { Id = SettingsDefaults.NewCardId(), Kind = CardKind.Processes });
        Assert.False(SettingsValidator.CanAddCard(cards, CardKind.Processes));
        Assert.True(SettingsValidator.CanAddCard(cards, CardKind.Energy));
    }

    [Theory]
    [InlineData(2, 6, 4, true)]
    [InlineData(3, 0, 1, false)]
    [InlineData(0, 0, 1, false)]
    [InlineData(1, 7, 1, false)]
    [InlineData(1, 0, 0, false)]
    public void IsCardValid_CountsOfBigSmallSeries_Limits(int big, int small, int series, bool expected)
    {
        var card = SettingsDefaults.Card(CardKind.Cpu);
        card.Big = [.. Enumerable.Repeat(RoleIds.CpuTemperature, big)];
        card.Small = [.. Enumerable.Repeat(RoleIds.CpuPower, small)];
        card.Series = [.. Enumerable.Repeat(RoleIds.CpuLoad, series)];
        Assert.Equal(expected, SettingsValidator.IsCardValid(card));
    }

    // ---- オーバーレイ(9.17、AC-76) ----

    private static OverlayPreset NormalizedPreset(Action<OverlayPreset> change, out IReadOnlyList<string> w)
    {
        var p = SettingsDefaults.Preset();
        change(p);
        return Normalized(x => x.Overlay.Presets = [p], out w).Overlay.Presets[0];
    }

    [Theory]
    [InlineData(12, 12)]
    [InlineData(11, 12)]
    [InlineData(40, 40)]
    [InlineData(41, 40)]
    [InlineData(50, 40)]
    public void Normalize_FontSize_ClampedTo12To40(int size, int expected)
    {
        var p = NormalizedPreset(x => x.Font.Size = size, out _);
        Assert.Equal(expected, p.Font.Size);
    }

    [Fact]
    public void Normalize_UnknownLayout_BackToVertical()
    {
        var p = NormalizedPreset(x => x.Layout = (OverlayLayout)9, out var w);
        Assert.Equal(OverlayLayout.Vertical, p.Layout);
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_NineRows_KeepsEight()
    {
        var p = NormalizedPreset(x => x.Rows = [.. Enumerable.Range(0, 9).Select(i => new OverlayRow { Label = $"R{i}", Values = [new OverlayValue { Ref = RoleIds.CpuLoad }] })], out var w);
        Assert.Equal(8, p.Rows.Count);
        Assert.Equal("R7", p.Rows[^1].Label);
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_FourValuesInRow_KeepsThree()
    {
        var p = NormalizedPreset(x => x.Rows = [new OverlayRow { Values = [.. Enumerable.Range(0, 4).Select(_ => new OverlayValue { Ref = RoleIds.CpuLoad })] }], out var w);
        Assert.Equal(3, p.Rows[0].Values.Count);
        Assert.Single(w);
    }

    [Fact]
    public void Normalize_SixPresets_KeepsFive()
    {
        var s = Normalized(x => x.Overlay.Presets = [.. Enumerable.Range(0, 6).Select(i => { var p = SettingsDefaults.Preset(); p.Name = $"P{i}"; return p; })], out var w);
        Assert.Equal(5, s.Overlay.Presets.Count);
        Assert.Equal("P4", s.Overlay.Presets[^1].Name);
        Assert.Single(w);
    }

    [Theory]
    [InlineData(-1, 0, 0, 0)]
    [InlineData(500, 501, 500, 500)]
    public void Normalize_Offsets_ClampedTo0To500(int x, int y, int expectedX, int expectedY)
    {
        var p = NormalizedPreset(pr => { pr.OffsetX = x; pr.OffsetY = y; }, out _);
        Assert.Equal(expectedX, p.OffsetX);
        Assert.Equal(expectedY, p.OffsetY);
    }

    [Theory]
    [InlineData(0.8, 0.8, 0.2, 0.2)]
    [InlineData(0.81, 0.8, 0.19, 0.2)]
    public void Normalize_Opacities_Clamped(double bg, double expectedBg, double all, double expectedAll)
    {
        var p = NormalizedPreset(pr => { pr.Background.Opacity = bg; pr.Opacity = all; }, out _);
        Assert.Equal(expectedBg, p.Background.Opacity);
        Assert.Equal(expectedAll, p.Opacity);
    }

    [Theory]
    [InlineData(12, 12, 24, 24, 0)]
    [InlineData(13, 12, 25, 24, 2)]
    public void Normalize_BackgroundRadiusAndPadding_Clamped(int radius, int expectedRadius, int padding, int expectedPadding, int warnings)
    {
        var p = NormalizedPreset(pr => { pr.Background.Radius = radius; pr.Background.Padding = padding; }, out var w);
        Assert.Equal(expectedRadius, p.Background.Radius);
        Assert.Equal(expectedPadding, p.Background.Padding);
        Assert.Equal(warnings, w.Count);
    }

    [Theory]
    [InlineData("#1A2b3C", "#1A2b3C")]
    [InlineData("red", null)]
    [InlineData("#12345", null)]
    [InlineData("#12345G", null)]
    public void Normalize_Colors_InvalidBackToSkinColor(string color, string? expected)
    {
        var p = NormalizedPreset(pr => { pr.Background.Color = color; pr.Colors.Label = color; }, out _);
        Assert.Equal(expected, p.Background.Color);
        var colors = p.Colors;
        Assert.Equal(expected, colors.Label);
    }

    [Theory]
    [InlineData("SameAsApp", "SameAsApp")]
    [InlineData("Hud", "Hud")]
    [InlineData("Neon", "SameAsApp")]
    public void Normalize_PresetSkin_UnknownBackToSameAsApp(string skin, string expected)
    {
        var p = NormalizedPreset(pr => pr.Skin = skin, out _);
        Assert.Equal(expected, p.Skin);
    }

    [Theory]
    [InlineData(20, 20)]
    [InlineData(21, 20)]
    public void Normalize_PresetNameOver20_Truncated(int length, int expected)
    {
        var p = NormalizedPreset(pr => pr.Name = new string('n', length), out _);
        Assert.Equal(expected, p.Name.Length);
    }

    [Theory]
    [InlineData(12, 12)]
    [InlineData(13, 12)]
    public void Normalize_RowLabelOver12_Truncated(int length, int expected)
    {
        var p = NormalizedPreset(pr => pr.Rows[0].Label = new string('l', length), out _);
        Assert.Equal(expected, p.Rows[0].Label.Length);
    }

    [Theory]
    [InlineData(RoleIds.CpuClock, "GHz", "GHz")]
    [InlineData(RoleIds.CpuTemperature, "GHz", "Auto")]
    [InlineData(RoleIds.MemoryUsed, "TB", "TB")]
    [InlineData(RoleIds.GpuVramUsed, "GB", "GB")]
    [InlineData("/a/0/voltage/0", "mV", "mV")]
    [InlineData("/a/0/voltage/0", "kV", "Auto")]
    public void Normalize_ValueUnit_OnlyFromTable(string valueRef, string unit, string expected)
    {
        var p = NormalizedPreset(pr => pr.Rows = [new OverlayRow { Values = [new OverlayValue { Ref = valueRef, Unit = unit }] }], out _);
        Assert.Equal(expected, p.Rows[0].Values[0].Unit);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(-1, 0)]
    public void Normalize_Decimals_ClampedTo0To2(int decimals, int expected)
    {
        var p = NormalizedPreset(pr => pr.Rows[0].Values[0].Decimals = decimals, out _);
        Assert.Equal(expected, p.Rows[0].Values[0].Decimals);
    }

    [Fact]
    public void Normalize_ListValueInOverlay_DroppedAndEmptyRowDropped()
    {
        var p = NormalizedPreset(pr => pr.Rows = [new OverlayRow { Values = [new OverlayValue { Ref = RoleIds.StorageDrives }] }], out var w);
        Assert.Empty(p.Rows);
        Assert.Equal(2, w.Count);
    }

    [Fact]
    public void Normalize_ActivePresetOutOfRange_BackToZero()
    {
        var s = Normalized(x => { x.Overlay.Presets = [SettingsDefaults.Preset(), SettingsDefaults.Preset()]; x.Overlay.ActivePreset = 2; }, out _);
        Assert.Equal(0, s.Overlay.ActivePreset);
    }

    [Fact]
    public void Normalize_MonitorDeviceName_IsNotRewritten()
    {
        var p = NormalizedPreset(pr => pr.MonitorDeviceName = @"\\.\DISPLAY9", out var w);
        Assert.Equal(@"\\.\DISPLAY9", p.MonitorDeviceName);
        Assert.Empty(w);
    }

    [Fact]
    public void IsPresetValid_OutOfRange_FalseAndOriginalUnchanged()
    {
        var p = SettingsDefaults.Preset();
        Assert.True(SettingsValidator.IsPresetValid(p));

        p.Font.Size = 50;
        Assert.False(SettingsValidator.IsPresetValid(p));
        Assert.Equal(50, p.Font.Size);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public void CanAddPreset_Count_Limit5(int count, bool expected) => Assert.Equal(expected, SettingsValidator.CanAddPreset(count));

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void CanDeletePreset_LastOne_Refused(int count, bool expected) => Assert.Equal(expected, SettingsValidator.CanDeletePreset(count));

    [Theory]
    [InlineData("", false)]
    [InlineData("a", true)]
    [InlineData("12345678901234567890", true)]
    [InlineData("123456789012345678901", false)]
    public void IsPresetNameValid_Length_1To20(string name, bool expected) => Assert.Equal(expected, SettingsValidator.IsPresetNameValid(name));
}
