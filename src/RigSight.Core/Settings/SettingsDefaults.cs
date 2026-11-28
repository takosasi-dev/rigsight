// 初期の状態: ダッシュボードの5枚のカード(仕様書 9.14)、既定のプリセット(9.17)、例のルール3つ(9.8・FR-33)と clear の既定値。
// 呼ぶたびに新しい実体を返す(画面が書き換えても既定は変わらない)。
using RigSight.Core.Catalog;
using RigSight.Core.Model;

namespace RigSight.Core.Settings;

public static class SettingsDefaults
{
    /// <summary>区分のカードの id と kind の対応。並びは 9.14 の表の順。</summary>
    public static IReadOnlyList<(string Id, CardKind Kind)> RegionalCards { get; } =
    [
        ("cpu", CardKind.Cpu),
        ("gpu", CardKind.Gpu),
        ("memory", CardKind.Memory),
        ("storage", CardKind.Storage),
        ("motherboard", CardKind.Motherboard),
    ];

    /// <summary>区分のカードの id なら、その kind。違えば null。</summary>
    public static CardKind? RegionalKindOf(string? id)
    {
        foreach (var (cardId, kind) in RegionalCards)
        {
            if (cardId == id)
            {
                return kind;
            }
        }
        return null;
    }

    public static List<DashboardCard> Cards() => [.. RegionalCards.Select(c => Card(c.Kind))];

    /// <summary>区分のカード1枚の初期の状態。区分でない kind は ArgumentOutOfRangeException。</summary>
    public static DashboardCard Card(CardKind kind) => kind switch
    {
        CardKind.Cpu => Make("cpu", kind, CardForm.Graph,
            [RoleIds.CpuTemperature, RoleIds.CpuLoad], [RoleIds.CpuPower, RoleIds.CpuClock], [RoleIds.CpuTemperature, RoleIds.CpuLoad]),
        CardKind.Gpu => Make("gpu", kind, CardForm.Graph,
            [RoleIds.GpuTemperature, RoleIds.GpuLoad], [RoleIds.GpuHotSpot, RoleIds.GpuPower, RoleIds.GpuVramUsed], [RoleIds.GpuTemperature, RoleIds.GpuLoad]),
        CardKind.Memory => Make("memory", kind, CardForm.Number,
            [RoleIds.MemoryUsed], [RoleIds.MemoryLoad, RoleIds.MemoryAvailable], []),
        CardKind.Storage => Make("storage", kind, CardForm.Number, [RoleIds.StorageDrives], [], []),
        CardKind.Motherboard => Make("motherboard", kind, CardForm.Number,
            [RoleIds.MotherboardTemperature], [RoleIds.MotherboardFans], []),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "区分のカードではありません"),
    };

    private static DashboardCard Make(string id, CardKind kind, CardForm form, List<string> big, List<string> small, List<string> series) =>
        new() { Id = id, Kind = kind, Form = form, Big = big, Small = small, Series = series, RangeSeconds = 60 };

    /// <summary>自由なカード・重いプロセス・電力量のカードの新しい id。</summary>
    public static string NewCardId() => "custom-" + Guid.NewGuid().ToString("D");

    /// <summary>既定のプリセット「ゲーム」(9.17 の「既定のプリセット(初回)」)。</summary>
    public static OverlayPreset Preset() => new()
    {
        Rows =
        [
            Row("CPU", Value(RoleIds.CpuTemperature, 1), Value(RoleIds.CpuLoad, 0)),
            Row("GPU", Value(RoleIds.GpuTemperature, 1), Value(RoleIds.GpuLoad, 0)),
            Row("VRAM", Value(RoleIds.GpuVramUsed, 1, "GB")),
            Row("RAM", Value(RoleIds.MemoryUsed, 1)),
        ],
    };

    private static OverlayRow Row(string label, params OverlayValue[] values) => new() { Label = label, Values = [.. values] };

    private static OverlayValue Value(string valueRef, int decimals, string unit = "Auto") =>
        new() { Ref = valueRef, Decimals = decimals, Unit = unit };

    /// <summary>例のルール3つ。全部無効。数値は例で、安全の基準ではない(INV-8)。</summary>
    public static List<AlertRule> ExampleRules() =>
    [
        ExampleRule(RoleIds.CpuTemperature, 90),
        ExampleRule(RoleIds.GpuTemperature, 85),
        ExampleRule(RoleIds.StorageFirstTemperature, 65),
    ];

    private static AlertRule ExampleRule(string sensor, double threshold) => new()
    {
        Enabled = false,
        Sensor = sensor,
        Comparison = Comparison.GreaterOrEqual,
        Threshold = threshold,
        Clear = DefaultClear(SensorKind.Temperature, Comparison.GreaterOrEqual, threshold),
    };

    /// <summary>
    /// clear の既定値(9.8)。温度は threshold ∓ 5、それ以外は threshold × 0.95 / × 1.05。
    /// 掛け算で向きが逆になる(threshold が 0 以下)ときは ∓ 5 にする。
    /// </summary>
    public static double DefaultClear(SensorKind kind, Comparison comparison, double threshold)
    {
        var greater = comparison == Comparison.GreaterOrEqual;
        var byStep = greater ? threshold - 5 : threshold + 5;
        if (kind == SensorKind.Temperature)
        {
            return byStep;
        }
        var byRatio = greater ? threshold * 0.95 : threshold * 1.05;
        return SettingsValidator.IsClearValid(comparison, threshold, byRatio) ? byRatio : byStep;
    }
}
