// ダッシュボードの WPF に依らない判定を確かめる: 値の文字列(VRAM・メモリ・寿命)、値の参照の状態、カードの状態の優先順、
// 列の中の上下の入れ替え、カードを足せるか、表示の形の切り替え、編集の写しが元と切れていること。
using RigSight.App.Pages.Dashboard;
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.App.Tests.Dashboard;

public sealed class DashboardLogicTests
{
    private static SensorInfo S(DeviceKind device, string hwId, SensorKind kind, string name, int index) =>
        new(new SensorKey($"{hwId}/{kind.ToString().ToLowerInvariant()}/{index}"), device, "hw", hwId, kind, name, index);

    private static readonly SensorInfo CpuTemp = S(DeviceKind.Cpu, "/intelcpu/0", SensorKind.Temperature, "CPU Package", 0);
    private static readonly SensorInfo CpuLoad = S(DeviceKind.Cpu, "/intelcpu/0", SensorKind.Load, "CPU Total", 0);
    private static readonly SensorInfo BoardTemp = S(DeviceKind.Motherboard, "/lpc/nct0000", SensorKind.Temperature, "Temperature #1", 1);

    private static SensorCatalog Catalog(bool board = true, Dictionary<string, string>? manual = null)
    {
        List<SensorInfo> sensors = board ? [CpuTemp, CpuLoad, BoardTemp] : [CpuTemp, CpuLoad];
        return new SensorCatalog(sensors, new Dictionary<string, string>(), manual ?? []);
    }

    private static readonly DeviceStatus[] AllOpen =
        [.. Enum.GetValues<DeviceKind>().Select(d => new DeviceStatus(d, true, null))];

    // ---- 文字列 ----

    [Theory]
    [InlineData(3993.6, 8192.0, "3.9 / 8.0")]
    [InlineData(4096.0, null, "4.0")]
    [InlineData(null, 8192.0, "—")]
    [InlineData(0.0, 8192.0, "0.0 / 8.0")]
    public void VramText_UsedAndTotalMb_IsGbWithOneDecimal(double? used, double? total, string expected) =>
        Assert.Equal(expected, DashboardLogic.VramText(used, total));

    [Theory]
    [InlineData(13.2, 18.8, "13.2 / 32.0")]
    [InlineData(13.2, null, "13.2")]
    [InlineData(null, 18.8, "—")]
    public void MemoryText_UsedAndAvailable_TotalIsSum(double? used, double? available, string expected) =>
        Assert.Equal(expected, DashboardLogic.MemoryText(used, available));

    [Theory]
    [InlineData(97.0, null, "残り寿命 97 %")]
    [InlineData(97.0, 3.0, "残り寿命 97 %")]
    [InlineData(null, 3.0, "寿命の消費 3 %")]   // 100 から引いて残りに直さない
    [InlineData(null, 0.0, "寿命の消費 0 %")]
    [InlineData(null, null, "—")]
    public void DriveHealth_RemainingLifeFirst_ThenPercentageUsedAsIs(double? remaining, double? used, string expected) =>
        Assert.Equal(expected, DashboardLogic.DriveHealth(new DriveRow("/nvme/0", "SSD", null, null, remaining, used)));

    [Theory]
    [InlineData(null, "セッションを始める")]
    [InlineData(0.0, "セッションを終える(0:00:00)")]
    [InlineData(3723.0, "セッションを終える(1:02:03)")]
    public void SessionButtonText_Elapsed_ShowsHms(double? seconds, string expected) =>
        Assert.Equal(expected, DashboardLogic.SessionButtonText(seconds is { } s ? TimeSpan.FromSeconds(s) : null));

    [Theory]
    [InlineData("CPU 温度", "CPU", "温度")]
    [InlineData("メモリ使用量", "メモリ", "使用量")]
    [InlineData("VRAM 使用量", "GPU", "VRAM 使用量")]
    [InlineData("CPU", "CPU", "CPU")]
    [InlineData("CPU 温度", null, "CPU 温度")]
    public void ShortLabel_CardTitlePrefix_IsDropped(string label, string? title, string expected) =>
        Assert.Equal(expected, DashboardLogic.ShortLabel(label, title));

    [Theory]
    [InlineData(1023.0 * 1024 * 1024, "1023 MB")]
    [InlineData(1024.0 * 1024 * 1024, "1.0 GB")]
    [InlineData(5300.0 * 1024 * 1024, "5.2 GB")]
    public void ProcessMemory_Bytes_SwitchesAtOneGb(double bytes, string expected) =>
        Assert.Equal(expected, DashboardLogic.ProcessMemory(bytes));

    // ---- 値の参照の状態 ----

    [Fact]
    public void Resolve_AssignedRole_IsOk()
    {
        var r = DashboardLogic.Resolve(RoleIds.CpuTemperature, Catalog(), loading: false);
        Assert.Equal(RefState.Ok, r.State);
        Assert.Equal(CpuTemp.Key, r.Key);
    }

    [Fact]
    public void Resolve_MotherboardTemperatureWithCandidates_IsUnassigned() =>
        Assert.Equal(RefState.Unassigned, DashboardLogic.Resolve(RoleIds.MotherboardTemperature, Catalog(), loading: false).State);

    [Fact]
    public void Resolve_MotherboardTemperatureWithoutBoard_IsMissing() =>
        Assert.Equal(RefState.Missing, DashboardLogic.Resolve(RoleIds.MotherboardTemperature, Catalog(board: false), loading: false).State);

    [Fact]
    public void Resolve_ManualKeyNotInList_IsMissingNotUnassigned()
    {
        var catalog = Catalog(manual: new() { [RoleIds.MotherboardTemperature] = "/lpc/nct0000/temperature/9" });
        Assert.Equal(RefState.Missing, DashboardLogic.Resolve(RoleIds.MotherboardTemperature, catalog, loading: false).State);
    }

    [Theory]
    [InlineData("/intelcpu/0/load/0", true)]
    [InlineData("/intelcpu/0/load/99", false)]
    public void Resolve_SensorKey_OkOnlyWhenListed(string key, bool ok) =>
        Assert.Equal(ok ? RefState.Ok : RefState.Missing, DashboardLogic.Resolve(key, Catalog(), loading: false).State);

    [Fact]
    public void Resolve_Loading_IsLoading() =>
        Assert.Equal(RefState.Loading, DashboardLogic.Resolve(RoleIds.CpuTemperature, Catalog(), loading: true).State);

    // ---- カードの状態の優先順 ----

    [Fact]
    public void StateOf_DeviceFailed_IsFailedWithFirstLine()
    {
        DeviceStatus[] statuses = [new(DeviceKind.Cpu, false, "読めません\r\n詳細"), new(DeviceKind.Gpu, true, null)];
        var state = DashboardLogic.StateOf(SettingsDefaults.Card(CardKind.Cpu), statuses, Catalog(), out var reason);
        Assert.Equal(CardState.Failed, state);
        Assert.Equal("読めません", reason);
    }

    [Fact]
    public void StateOf_NoStatusesYet_IsLoading() =>
        Assert.Equal(CardState.Loading, DashboardLogic.StateOf(SettingsDefaults.Card(CardKind.Cpu), [], Catalog(), out _));

    [Fact]
    public void StateOf_DeviceWithoutSensors_IsNoSensorsInDevice() =>
        Assert.Equal(CardState.NoSensorsInDevice, DashboardLogic.StateOf(SettingsDefaults.Card(CardKind.Motherboard), AllOpen, Catalog(board: false), out _));

    [Fact]
    public void StateOf_CustomCardAllKeysMissing_IsAllMissing()
    {
        var card = new DashboardCard { Id = SettingsDefaults.NewCardId(), Kind = CardKind.Custom, Title = "x", Big = ["/nothing/0/temperature/0"] };
        Assert.Equal(CardState.AllMissing, DashboardLogic.StateOf(card, AllOpen, Catalog(), out _));
    }

    [Fact]
    public void StateOf_MotherboardTemperatureUnassigned_IsNormal() =>
        Assert.Equal(CardState.Normal, DashboardLogic.StateOf(SettingsDefaults.Card(CardKind.Motherboard), AllOpen, Catalog(), out _));

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void AllFailed_EveryDeviceFailed_IsTrue(bool cpuFailed, bool gpuOpened, bool expected)
    {
        DeviceStatus[] statuses = [new(DeviceKind.Cpu, !cpuFailed, "a"), new(DeviceKind.Gpu, gpuOpened, "b")];
        Assert.Equal(expected, DashboardLogic.AllFailed(statuses, out _));
    }

    // ---- 編集 ----

    [Theory]
    [InlineData(0, -1, -1)] // cpu はグラフの列の一番上
    [InlineData(0, 1, 1)]   // cpu ↔ gpu
    [InlineData(1, 1, -1)]  // gpu はグラフの列の一番下(下の memory は数字の列)
    [InlineData(2, -1, -1)] // memory は数字の列の一番上
    [InlineData(2, 1, 3)]
    [InlineData(4, 1, -1)]
    public void MoveTarget_DefaultCards_StaysInColumn(int index, int direction, int expected) =>
        Assert.Equal(expected, DashboardLogic.MoveTarget(SettingsDefaults.Cards(), index, direction));

    [Fact]
    public void Move_GpuUp_SwapsWithCpu()
    {
        var cards = SettingsDefaults.Cards();
        Assert.True(DashboardLogic.Move(cards, 1, -1));
        Assert.Equal(["gpu", "cpu", "memory", "storage", "motherboard"], cards.Select(c => c.Id));
    }

    [Fact]
    public void NewCard_CustomDefault_IsValid()
    {
        var card = DashboardLogic.NewCard(SettingsDefaults.Cards(), CardKind.Custom);
        Assert.NotNull(card);
        Assert.True(SettingsValidator.IsCardValid(card));
    }

    [Theory]
    [InlineData(11, true)]
    [InlineData(12, false)]
    public void NewCard_AtTwelve_IsRefused(int count, bool expected)
    {
        var cards = SettingsDefaults.Cards();
        while (cards.Count < count)
        {
            cards.Add(DashboardLogic.NewCard(cards, CardKind.Custom)!);
        }
        Assert.Equal(expected, DashboardLogic.NewCard(cards, CardKind.Custom) is not null);
    }

    [Fact]
    public void NewCard_SecondEnergy_IsRefused()
    {
        var cards = SettingsDefaults.Cards();
        cards.Add(DashboardLogic.NewCard(cards, CardKind.Energy)!);
        Assert.True(SettingsValidator.IsCardValid(cards[^1]));
        Assert.Null(DashboardLogic.NewCard(cards, CardKind.Energy));
    }

    [Fact]
    public void SetForm_GraphToNumber_ClearsSeriesAndStaysValid()
    {
        var card = SettingsDefaults.Card(CardKind.Cpu);
        Assert.True(DashboardLogic.SetForm(card, CardForm.Number, _ => SensorKind.Temperature));
        Assert.Empty(card.Series);
        Assert.True(SettingsValidator.IsCardValid(card));
    }

    [Fact]
    public void SetForm_NumberToGraph_AddsOneSeriesAndStaysValid()
    {
        var card = SettingsDefaults.Card(CardKind.Memory);
        Assert.True(DashboardLogic.SetForm(card, CardForm.Graph, r => Roles.Find(r)?.Kind));
        Assert.Equal([RoleIds.MemoryUsed], card.Series);
        Assert.True(SettingsValidator.IsCardValid(card));
    }

    [Fact]
    public void SetForm_OnlyListValues_CannotBeGraph()
    {
        var card = SettingsDefaults.Card(CardKind.Storage);
        Assert.False(DashboardLogic.SetForm(card, CardForm.Graph, r => Roles.Find(r)?.Kind));
        Assert.Equal(CardForm.Number, card.Form);
    }

    [Fact]
    public void Clone_ChangeCopy_OriginalUntouched()
    {
        var original = SettingsDefaults.Cards();
        original[0].GaugeRanges = new() { [RoleIds.CpuTemperature] = new GaugeRange { Min = 30, Max = 100 } };
        var copy = DashboardLogic.Clone(original);
        copy[0].Big.Add(RoleIds.CpuPower);
        copy[0].GaugeRanges![RoleIds.CpuTemperature].Max = 90;
        copy[1].Hidden = true;
        Assert.Equal(2, original[0].Big.Count);
        Assert.Equal(100, original[0].GaugeRanges![RoleIds.CpuTemperature].Max);
        Assert.False(original[1].Hidden);
    }
}
