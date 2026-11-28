// ISensorDirectory の実装: 代表センサーの自動選択と手動の優先、別名、区分・台の一覧、ドライブとファンの一覧(仕様書 9.4・D-13・E-28・E-30)。
// 一覧(実物 + 合成)は SampleHub.Sensors をそのまま受け取り、ここでは合成を足さない。作った後は変わらない(作り直しで新しい実体)。
using RigSight.Core.Model;

namespace RigSight.Core.Catalog;

/// <summary>区分の中の1台(GPU が2枚なら2つ)。</summary>
public sealed record HardwareUnit(string HardwareIdentifier, string Name, string HardwareType);

public sealed class SensorCatalog : ISensorDirectory
{
    private const string RamHardwareId = "/ram";

    private readonly Dictionary<SensorKey, SensorInfo> _byKey = [];
    private readonly Dictionary<string, string> _aliases;
    private readonly Dictionary<string, SensorKey?> _representatives = new(StringComparer.Ordinal);

    /// <param name="sensors">SampleHub.Sensors(実物 + 1つの値になる合成)。</param>
    /// <param name="aliases">センサーの鍵 → 別名。使えない別名は無視する。</param>
    /// <param name="manualRepresentatives">役割の ID → 手で選んだセンサーの鍵。</param>
    public SensorCatalog(IReadOnlyList<SensorInfo> sensors, IReadOnlyDictionary<string, string> aliases,
        IReadOnlyDictionary<string, string> manualRepresentatives)
    {
        Sensors = sensors;
        foreach (var s in sensors)
        {
            _byKey.TryAdd(s.Key, s);
        }
        _aliases = aliases.Where(a => Aliases.IsValid(a.Value)).ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);

        var gpus = sensors.Where(s => s.Device == DeviceKind.Gpu && !s.Key.IsSynthetic).ToList();
        PrimaryGpuHardwareId = (gpus.FirstOrDefault(s => s.HardwareType is "GpuNvidia" or "GpuAmd") ?? gpus.FirstOrDefault())?.HardwareIdentifier;

        foreach (var role in Roles.All)
        {
            _representatives[role.Id] = role.IsList ? null
                : manualRepresentatives.TryGetValue(role.Id, out var manual) && manual.Length > 0 ? new SensorKey(manual)
                : AutoSelect(role);
        }
        RepresentativeKeys = [.. Roles.All
            .Where(r => !r.IsList)
            .Select(r => _representatives[r.Id])
            .OfType<SensorKey>()
            .Where(_byKey.ContainsKey)
            .Distinct()];
        AnyRepresentativeAssigned = Roles.All.Any(r => !r.Synthetic && _representatives[r.Id] is not null);
    }

    public IReadOnlyList<SensorInfo> Sensors { get; }

    /// <summary>代表センサーのうち、1つの値で今の一覧にある物の鍵(表の順、重複なし)。</summary>
    public IReadOnlyList<SensorKey> RepresentativeKeys { get; }

    /// <summary>主の GPU(E-28: GpuNvidia か GpuAmd の最初、無ければ最初の GPU)。GPU が無ければ null。</summary>
    public string? PrimaryGpuHardwareId { get; }

    /// <summary>合成でない役割に1つでも代表センサーがあるか。false なら「代表センサーを選んでください」の帯(E-30)。</summary>
    public bool AnyRepresentativeAssigned { get; }

    public SensorInfo? Find(SensorKey key) => _byKey.GetValueOrDefault(key);

    public string DisplayName(SensorKey key) =>
        _aliases.TryGetValue(key.Identifier, out var alias) ? alias
        : Find(key)?.LhmName ?? key.Identifier;

    /// <summary>
    /// 手で選んだ鍵は、今の一覧に無くてもそのまま返す(FR-59: 「—」と出し、設定は消さない。自動選択に置き換えない)。
    /// 一覧の役割(Storage.Drives・Motherboard.Fans)は null(Drives・Fans で引く)。
    /// </summary>
    public SensorKey? Representative(string roleId) => _representatives.GetValueOrDefault(roleId);

    public SensorKey? Resolve(string valueRef)
    {
        var key = Roles.IsRoleId(valueRef) ? Representative(valueRef) : new SensorKey(valueRef);
        return key is { } k && _byKey.ContainsKey(k) ? k : null;
    }

    /// <summary>その区分のセンサー(合成を含む)。一覧の順。</summary>
    public IReadOnlyList<SensorInfo> ByDevice(DeviceKind device) => [.. Sensors.Where(s => s.Device == device)];

    /// <summary>その区分の台の一覧(合成は含まない)。一覧に出てきた順。</summary>
    public IReadOnlyList<HardwareUnit> Units(DeviceKind device) =>
    [
        .. Sensors.Where(s => s.Device == device && !s.Key.IsSynthetic)
            .DistinctBy(s => s.HardwareIdentifier)
            .Select(s => new HardwareUnit(s.HardwareIdentifier, s.HardwareName, s.HardwareType)),
    ];

    /// <summary>ストレージの台ごとに1行(Storage.Drives)。センサーが無い欄は null。</summary>
    public IReadOnlyList<DriveRow> Drives(IReadOnlyDictionary<SensorKey, double?> values) =>
    [
        .. Units(DeviceKind.Storage).Select(u =>
        {
            var mine = Sensors.Where(s => s.HardwareIdentifier == u.HardwareIdentifier && !s.Key.IsSynthetic).ToList();
            double? Value(string name, SensorKind? kind = null) =>
                mine.FirstOrDefault(s => s.LhmName == name && (kind is null || s.Kind == kind)) is { } hit
                && values.GetValueOrDefault(hit.Key) is { } v && double.IsFinite(v) ? v : null;
            return new DriveRow(u.HardwareIdentifier, u.Name,
                Value("Temperature", SensorKind.Temperature), Value("Used Space"), Value("Remaining Life"), Value("Percentage Used"));
        }),
    ];

    /// <summary>マザーボードのファンのうち、値が 0 より大きい物(Motherboard.Fans)。全部値なしなら空。</summary>
    public IReadOnlyList<FanRow> Fans(IReadOnlyDictionary<SensorKey, double?> values) =>
    [
        .. Sensors.Where(s => s.Device == DeviceKind.Motherboard && s.Kind == SensorKind.Fan && !s.Key.IsSynthetic)
            .Select(s => (s.Key, Value: values.GetValueOrDefault(s.Key)))
            .Where(f => f.Value is { } v && double.IsFinite(v) && v > 0)
            .Select(f => new FanRow(f.Key, DisplayName(f.Key), f.Value!.Value)),
    ];

    private SensorKey? AutoSelect(RoleDefinition role)
    {
        if (role.Synthetic)
        {
            var key = RoleIds.SyntheticKey(role.Id);
            return _byKey.ContainsKey(key) ? key : null;
        }
        var pool = Sensors.Where(s => s.Device == role.Device && s.Kind == role.Kind && !s.Key.IsSynthetic).ToList();
        if (role.Device == DeviceKind.Memory
            && Sensors.Any(s => s.Device == DeviceKind.Memory && s.HardwareIdentifier == RamHardwareId))
        {
            pool = [.. pool.Where(s => s.HardwareIdentifier == RamHardwareId)];
        }
        else if (role.Device == DeviceKind.Gpu)
        {
            pool = [.. pool.Where(s => s.HardwareIdentifier == PrimaryGpuHardwareId)];
        }
        foreach (var name in role.Candidates)
        {
            if (pool.FirstOrDefault(s => s.LhmName == name) is { } hit)
            {
                return hit.Key;
            }
        }
        return null;
    }
}
