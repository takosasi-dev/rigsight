// テスト共通の偽物: 時刻・センサー源・一時フォルダ。センサーの名前は実機で採った物と同じ形にしている。
using RigSight.Core.Model;

namespace RigSight.Core.Tests.Support;

public sealed class FakeClock : IClock
{
    public FakeClock(DateTime? utcNow = null) =>
        UtcNow = utcNow ?? new DateTime(2026, 10, 27, 4, 8, 49, DateTimeKind.Utc);

    public DateTime UtcNow { get; set; }

    public void Advance(TimeSpan by) => UtcNow += by;
    public void AdvanceSeconds(double seconds) => UtcNow += TimeSpan.FromSeconds(seconds);
}

public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rigsight-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }
    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // 後片付けの失敗でテストを落とさない
        }
    }
}

public sealed class FakeSensorSource : ISensorSource
{
    private readonly List<SensorInfo> _infos = [];

    public Dictionary<SensorKey, double?> Values { get; } = [];
    public HashSet<DeviceKind> FailOpen { get; } = [];
    /// <summary>設定すると Read のたびに呼ばれ、戻り値が Values に上書きされる。</summary>
    public Func<DateTime, IReadOnlyDictionary<SensorKey, double?>>? OnRead { get; set; }
    public int OpenCount { get; private set; }
    public int ReadCount { get; private set; }
    public int RescanCount { get; private set; }

    public IReadOnlyList<SensorInfo> Sensors => _infos;

    public SensorKey Add(DeviceKind device, SensorKind kind, string name, string identifier,
        double? value = null, string hardwareName = "", string hardwareId = "", string hardwareType = "")
    {
        var key = new SensorKey(identifier);
        var hwId = hardwareId.Length > 0 ? hardwareId : DefaultHardwareId(identifier);
        var index = int.TryParse(identifier[(identifier.LastIndexOf('/') + 1)..], out var i) ? i : 0;
        _infos.Add(new SensorInfo(key, device, hardwareName, hwId, kind, name, index)
        {
            HardwareType = hardwareType.Length > 0 ? hardwareType : device.ToString(),
            LhmSensorType = kind.ToString(),
        });
        Values[key] = value;
        return key;
    }

    public void Remove(SensorKey key)
    {
        _infos.RemoveAll(s => s.Key == key);
        Values.Remove(key);
    }

    private static string DefaultHardwareId(string identifier)
    {
        // "/intelcpu/0/temperature/10" → "/intelcpu/0"、"/ram/data/0" → "/ram"
        var parts = identifier.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 4 ? $"/{parts[0]}/{parts[1]}" : $"/{parts[0]}";
    }

    public IReadOnlyList<DeviceStatus> Open()
    {
        OpenCount++;
        return [.. Enum.GetValues<DeviceKind>().Select(d =>
            FailOpen.Contains(d)
                ? new DeviceStatus(d, false, "InvalidOperationException: 開けませんでした")
                : new DeviceStatus(d, true, null))];
    }

    public SampleBatch Read(DateTime utcNow)
    {
        ReadCount++;
        if (OnRead is not null)
        {
            foreach (var (k, v) in OnRead(utcNow))
            {
                Values[k] = v;
            }
        }
        var values = _infos
            .Where(s => !FailOpen.Contains(s.Device))
            .ToDictionary(s => s.Key, s => Clean(Values.GetValueOrDefault(s.Key)));
        return new SampleBatch(utcNow, values);
    }

    private static double? Clean(double? v) => v is { } d && double.IsFinite(d) ? d : null;

    public IReadOnlyList<DeviceStatus> Rescan()
    {
        RescanCount++;
        OpenCount--;
        return Open();
    }

    public void Dispose()
    {
    }

    /// <summary>
    /// 実機(8 コア 16 スレッドの Intel CPU + NVIDIA の外付け GPU のデスクトップ)で採った名前と Identifier の形。
    /// マザーボードとストレージは実機でまだ採れていないので入れていない(要る試験は自分で Add する)。
    /// </summary>
    public static FakeSensorSource RealDesktop(int cores = 8)
    {
        var s = new FakeSensorSource();
        const string cpu = "Example CPU 8-Core";
        s.Add(DeviceKind.Cpu, SensorKind.Load, "CPU Total", "/intelcpu/0/load/0", 50, cpu);
        s.Add(DeviceKind.Cpu, SensorKind.Load, "CPU Core Max", "/intelcpu/0/load/1", 68, cpu);
        for (var c = 1; c <= cores; c++)
        {
            s.Add(DeviceKind.Cpu, SensorKind.Load, $"CPU Core #{c} Thread #1", $"/intelcpu/0/load/{c * 2}", 55, cpu);
            s.Add(DeviceKind.Cpu, SensorKind.Load, $"CPU Core #{c} Thread #2", $"/intelcpu/0/load/{c * 2 + 1}", 35, cpu);
        }
        s.Add(DeviceKind.Cpu, SensorKind.Temperature, "Core Max", "/intelcpu/0/temperature/0", 62, cpu);
        s.Add(DeviceKind.Cpu, SensorKind.Temperature, "Core Average", "/intelcpu/0/temperature/1", 58, cpu);
        for (var c = 1; c <= cores; c++)
        {
            s.Add(DeviceKind.Cpu, SensorKind.Temperature, $"CPU Core #{c}", $"/intelcpu/0/temperature/{c + 1}", 57 + c % 3, cpu);
        }
        s.Add(DeviceKind.Cpu, SensorKind.Temperature, "CPU Package", $"/intelcpu/0/temperature/{cores + 2}", 63, cpu);
        for (var c = 1; c <= cores; c++)
        {
            s.Add(DeviceKind.Cpu, SensorKind.Temperature, $"CPU Core #{c} Distance to TjMax", $"/intelcpu/0/temperature/{cores + 2 + c}", 40, cpu);
            s.Add(DeviceKind.Cpu, SensorKind.Clock, $"CPU Core #{c}", $"/intelcpu/0/clock/{c}", 4200 + c * 10, cpu);
        }
        s.Add(DeviceKind.Cpu, SensorKind.Power, "CPU Package", "/intelcpu/0/power/0", 65, cpu);
        s.Add(DeviceKind.Cpu, SensorKind.Power, "CPU Cores", "/intelcpu/0/power/1", 50, cpu);

        const string gpu = "Example GPU 8GB";
        void G(SensorKind kind, string name, string id, double v) =>
            s.Add(DeviceKind.Gpu, kind, name, id, v, gpu, hardwareType: "GpuNvidia");
        G(SensorKind.Temperature, "GPU Core", "/gpu-nvidia/0/temperature/0", 46);
        G(SensorKind.Temperature, "GPU Hot Spot", "/gpu-nvidia/0/temperature/2", 58);
        G(SensorKind.Temperature, "GPU Memory Junction", "/gpu-nvidia/0/temperature/3", 54);
        G(SensorKind.Clock, "GPU Core", "/gpu-nvidia/0/clock/0", 1770);
        G(SensorKind.Fan, "GPU Fan 1", "/gpu-nvidia/0/fan/1", 1392);
        G(SensorKind.Fan, "GPU Fan 2", "/gpu-nvidia/0/fan/2", 1392);
        G(SensorKind.Control, "GPU Fan 1", "/gpu-nvidia/0/control/1", 48);
        G(SensorKind.Load, "GPU Core", "/gpu-nvidia/0/load/0", 7);
        G(SensorKind.Load, "GPU Memory Controller", "/gpu-nvidia/0/load/1", 1);
        G(SensorKind.Load, "GPU Bus", "/gpu-nvidia/0/load/3", 17);
        G(SensorKind.Voltage, "GPU Core Voltage", "/gpu-nvidia/0/voltage/0", 0.962);
        G(SensorKind.SmallData, "GPU Memory Free", "/gpu-nvidia/0/smalldata/0", 6735);
        G(SensorKind.SmallData, "GPU Memory Used", "/gpu-nvidia/0/smalldata/1", 1456);
        G(SensorKind.SmallData, "GPU Memory Total", "/gpu-nvidia/0/smalldata/2", 8192);
        G(SensorKind.Power, "GPU Package", "/gpu-nvidia/0/power/0", 75.8);
        G(SensorKind.Throughput, "GPU PCIe Rx", "/gpu-nvidia/0/throughput/0", 716849152);

        // 実機では「Virtual Memory」が「Total Memory」より先に並び、同じ名前のセンサーを持つ
        s.Add(DeviceKind.Memory, SensorKind.Data, "Memory Used", "/vram/data/2", 42.36, "Virtual Memory");
        s.Add(DeviceKind.Memory, SensorKind.Data, "Memory Available", "/vram/data/3", 27.47, "Virtual Memory");
        s.Add(DeviceKind.Memory, SensorKind.Load, "Memory", "/vram/load/1", 60.66, "Virtual Memory");
        s.Add(DeviceKind.Memory, SensorKind.Data, "Memory Used", "/ram/data/0", 24.19, "Total Memory");
        s.Add(DeviceKind.Memory, SensorKind.Data, "Memory Available", "/ram/data/1", 7.64, "Total Memory");
        s.Add(DeviceKind.Memory, SensorKind.Load, "Memory", "/ram/load/0", 76.0, "Total Memory");
        return s;
    }
}
