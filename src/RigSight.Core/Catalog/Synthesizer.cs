// 1つの値になる合成の値(rigsight:Cpu.Clock・rigsight:Cpu.MaxCoreLoad・rigsight:Storage.FirstTemperature)の計算(仕様書 9.4)。
// 元のセンサーが一覧に1つも無い合成は作らない。元が全部値なしなら合成も値なし(AC-7)。
using RigSight.Core.Model;

namespace RigSight.Core.Catalog;

public sealed class Synthesizer
{
    public const string HardwareName = "RigSight";
    public const string HardwareIdentifier = "rigsight";

    private static readonly HashSet<string> NotCoreLoads = new(["CPU Total", "CPU Core Max", "Core Max"], StringComparer.Ordinal);
    private const string BusSpeed = "Bus Speed";
    private const string StorageTemperature = "Temperature";

    private readonly (SensorKey Key, SensorKey[] Sources, bool Max)[] _items;

    /// <param name="real">実物のセンサー(合成は入れない)。</param>
    public Synthesizer(IReadOnlyList<SensorInfo> real)
    {
        var cpuClocks = real.Where(s => s.Device == DeviceKind.Cpu && s.Kind == SensorKind.Clock && s.LhmName != BusSpeed)
            .Select(s => s.Key).ToArray();
        var coreLoads = real.Where(s => s.Device == DeviceKind.Cpu && s.Kind == SensorKind.Load && !NotCoreLoads.Contains(s.LhmName))
            .Select(s => s.Key).ToArray();
        var firstStorage = real.FirstOrDefault(s => s.Device == DeviceKind.Storage && !s.Key.IsSynthetic)?.HardwareIdentifier;
        var storageTemp = real.Where(s => s.Device == DeviceKind.Storage && s.HardwareIdentifier == firstStorage
                && s.Kind == SensorKind.Temperature && s.LhmName == StorageTemperature)
            .Select(s => s.Key).Take(1).ToArray();

        var items = new List<(SensorKey, SensorKey[], bool)>();
        var infos = new List<SensorInfo>();
        void Add(string roleId, SensorKey[] sources, bool max)
        {
            if (sources.Length == 0)
            {
                return;
            }
            var role = Roles.Find(roleId)!;
            var key = RoleIds.SyntheticKey(roleId);
            items.Add((key, sources, max));
            infos.Add(new SensorInfo(key, role.Device, HardwareName, HardwareIdentifier, role.Kind, role.Label, 0)
            {
                LhmSensorType = role.Kind.ToString(),
            });
        }
        Add(RoleIds.CpuClock, cpuClocks, max: false);
        Add(RoleIds.CpuMaxCoreLoad, coreLoads, max: true);
        Add(RoleIds.StorageFirstTemperature, storageTemp, max: false);
        _items = [.. items];
        Sensors = infos;
    }

    /// <summary>作った合成のセンサー(元が一覧にある物だけ)。</summary>
    public IReadOnlyList<SensorInfo> Sensors { get; }

    /// <summary>合成の値を values に足す。元の値が全部値なしなら null を入れる。</summary>
    public void AddTo(Dictionary<SensorKey, double?> values)
    {
        foreach (var (key, sources, max) in _items)
        {
            double acc = max ? double.NegativeInfinity : 0;
            var n = 0;
            foreach (var source in sources)
            {
                if (values.GetValueOrDefault(source) is { } v && double.IsFinite(v))
                {
                    acc = max ? Math.Max(acc, v) : acc + v;
                    n++;
                }
            }
            values[key] = n == 0 ? null : max ? acc : acc / n;
        }
    }
}
