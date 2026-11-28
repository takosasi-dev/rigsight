// 担当 D のテスト用の ISensorDirectory と、D-30 の4つの組み合わせの合成の PC。
// 代表センサーは手で割り当てる(自動選択は担当 A の SensorCatalog の仕事なので、ここでは真似しない)。
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Sessions;

public sealed class StubDirectory(IReadOnlyList<SensorInfo> sensors, IReadOnlyDictionary<string, SensorKey>? roles = null) : ISensorDirectory
{
    private readonly IReadOnlyDictionary<string, SensorKey> _roles = roles ?? new Dictionary<string, SensorKey>();

    public IReadOnlyList<SensorInfo> Sensors { get; } = sensors;

    public Dictionary<SensorKey, string> Aliases { get; } = [];

    public SensorInfo? Find(SensorKey key) => Sensors.FirstOrDefault(s => s.Key == key);

    public string DisplayName(SensorKey key) =>
        Aliases.TryGetValue(key, out var a) ? a : Find(key)?.LhmName ?? key.Identifier;

    public SensorKey? Representative(string roleId) => _roles.TryGetValue(roleId, out var k) && Find(k) is not null ? k : null;

    public SensorKey? Resolve(string valueRef) =>
        Roles.IsRoleId(valueRef) ? Representative(valueRef) : Find(new SensorKey(valueRef))?.Key;

    public IReadOnlyList<SensorKey> RepresentativeKeys =>
        [.. Roles.All.Where(r => !r.IsList).Select(r => Representative(r.Id)).OfType<SensorKey>()];
}

/// <summary>合成の PC。Values に値を入れて Batch で取得の結果を作る。</summary>
public sealed class Machine
{
    public static readonly SensorKey MaxCoreLoad = RoleIds.SyntheticKey(RoleIds.CpuMaxCoreLoad);

    public required StubDirectory Directory { get; init; }
    public required IReadOnlyList<Gpu> Gpus { get; init; }
    public Dictionary<SensorKey, double?> Values { get; } = [];
    public SensorKey CpuTotal { get; init; }
    public SensorKey CpuTemperature { get; init; }
    public SensorKey MemoryLoad { get; init; }

    public sealed record Gpu(string HardwareId, string Name, SensorKey Load, SensorKey? Used, SensorKey? Total);

    public SampleBatch Batch(DateTime at) => new(at, new Dictionary<SensorKey, double?>(Values));

    /// <summary>GPU の使用率と VRAM の使用率(%)を入れる。VRAM の総量は 8192 MB。</summary>
    public void SetGpu(int index, double? load, double? vramPct = 10)
    {
        var g = Gpus[index];
        Values[g.Load] = load;
        if (g.Used is { } u && g.Total is { } t)
        {
            Values[t] = 8192;
            Values[u] = vramPct is { } p ? 8192 * p / 100 : null;
        }
    }

    public void SetCommon(double? maxCoreLoad, double? memoryLoad, double? cpuTotal = 40, double? cpuTemperature = 60)
    {
        Values[MaxCoreLoad] = maxCoreLoad;
        Values[MemoryLoad] = memoryLoad;
        Values[CpuTotal] = cpuTotal;
        Values[CpuTemperature] = cpuTemperature;
    }

    public enum GpuType { DesktopNvidia, LaptopNvidia, IntelIntegrated }

    /// <summary>
    /// cores コアの CPU(実機の名前の形)と、指定の GPU を持つ PC。
    /// 内蔵 GPU の実物のセンサー名は未確認のため、外付けと同じ GPU Core / GPU Memory Used・Total を仮に置く。
    /// </summary>
    public static Machine Create(int cores, params GpuType[] gpuTypes) => Create(cores, gpuTypes, vramTotal: true);

    public static Machine Create(int cores, GpuType[] gpuTypes, bool vramTotal)
    {
        var src = FakeSensorSource.RealDesktop(cores);
        // RealDesktop の GPU は外して、指定の物を足し直す
        foreach (var s in src.Sensors.Where(s => s.Device == DeviceKind.Gpu).ToList())
        {
            src.Remove(s.Key);
        }
        var gpus = new List<Gpu>();
        var nvidia = 0;
        foreach (var type in gpuTypes)
        {
            var (prefix, name, hwType) = type switch
            {
                GpuType.DesktopNvidia => ($"/gpu-nvidia/{nvidia++}", "Example GPU 8GB", "GpuNvidia"),
                GpuType.LaptopNvidia => ($"/gpu-nvidia/{nvidia++}", "NVIDIA GeForce RTX 4060 Laptop GPU", "GpuNvidia"),
                _ => ("/gpu-intel-integrated/0", "Intel(R) Iris(R) Xe Graphics", "GpuIntel"),
            };
            SensorKey Add(SensorKind kind, string n, string id) =>
                src.Add(DeviceKind.Gpu, kind, n, prefix + id, null, name, prefix, hwType);
            Add(SensorKind.Temperature, "GPU Core", "/temperature/0");
            Add(SensorKind.Clock, "GPU Core", "/clock/0");
            var load = Add(SensorKind.Load, "GPU Core", "/load/0");
            var used = Add(SensorKind.SmallData, "GPU Memory Used", "/smalldata/1");
            SensorKey? total = vramTotal ? Add(SensorKind.SmallData, "GPU Memory Total", "/smalldata/2") : null;
            gpus.Add(new Gpu(prefix, name, load, used, total));
        }
        var sensors = src.Sensors.ToList();
        sensors.Add(new SensorInfo(MaxCoreLoad, DeviceKind.Cpu, "", "", SensorKind.Load, "最も高いコアの使用率", 0));
        var cpuTotal = sensors.First(s => s.Kind == SensorKind.Load && s.LhmName == "CPU Total").Key;
        var cpuTemp = sensors.First(s => s.Kind == SensorKind.Temperature && s.LhmName == "CPU Package").Key;
        var memLoad = new SensorKey("/ram/load/0");
        var roles = new Dictionary<string, SensorKey>
        {
            [RoleIds.CpuLoad] = cpuTotal,
            [RoleIds.CpuTemperature] = cpuTemp,
            [RoleIds.CpuMaxCoreLoad] = MaxCoreLoad,
            [RoleIds.MemoryLoad] = memLoad,
        };
        if (gpus.Count > 0)
        {
            roles[RoleIds.GpuLoad] = gpus[0].Load;
        }
        var m = new Machine
        {
            Directory = new StubDirectory(sensors, roles),
            Gpus = gpus,
            CpuTotal = cpuTotal,
            CpuTemperature = cpuTemp,
            MemoryLoad = memLoad,
        };
        foreach (var (k, v) in src.Values)
        {
            m.Values[k] = v;
        }
        m.SetCommon(50, 50);
        for (var i = 0; i < gpus.Count; i++)
        {
            m.SetGpu(i, 50);
        }
        return m;
    }
}
