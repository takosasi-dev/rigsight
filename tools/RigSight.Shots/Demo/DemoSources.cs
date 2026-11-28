// 撮影用の作り物のセンサー源・仕様・プロセスの一覧。実機の値は使わず、時刻から決まる波形を返す。
// 名前の形は実機で採った物に合わせている(マザーボードとストレージは仮の名前)。
using RigSight.Core.Model;

namespace RigSight.Shots.Demo;

public sealed class DemoSensorSource : ISensorSource
{
    private readonly List<SensorInfo> _infos = [];
    private readonly Dictionary<SensorKey, Func<double, double?>> _waves = [];
    private readonly DateTime _origin;

    public const string CpuName = "Example CPU 8-Core";
    public const string GpuName = "Example GPU 8GB";
    public const string BoardName = "Example Board B000";
    public const string Ssd = "Example SSD 1TB";
    public const string Hdd = "Example HDD 4TB";

    /// <param name="withMotherboard">false にするとノート PC のように、マザーボードのセンサーが 0 個になる。</param>
    public DemoSensorSource(DateTime originUtc, bool withMotherboard = true)
    {
        _origin = originUtc;
        // ゲームを始めて負荷が上がり、途中で一度落ち着く、という 10 分の筋書き
        static double Load(double t) => 22 + 60 * Smooth((t - 40) / 50) - 35 * Smooth((t - 330) / 30) + 38 * Smooth((t - 420) / 40) + 6 * Math.Sin(t / 7) + 3 * Math.Sin(t / 2.3);
        static double Gpu(double t) => 8 + 91 * Smooth((t - 55) / 25) - 60 * Smooth((t - 330) / 25) + 62 * Smooth((t - 425) / 30) + 3 * Math.Sin(t / 3.1);
        static double Smooth(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);
        static double Lag(Func<double, double> f, double t, double seconds) => (f(t) + f(t - seconds / 2) + f(t - seconds)) / 3;

        Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Load, "CPU Total", 0, t => Clamp(Load(t)));
        Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Load, "CPU Core Max", 1, t => Clamp(Load(t) + 22));
        for (var c = 1; c <= 8; c++)
        {
            var k = c;
            Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Load, $"CPU Core #{c} Thread #1", c * 2, t => Clamp(Load(t) + 18 * Math.Sin(t / 5 + k)));
            Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Load, $"CPU Core #{c} Thread #2", c * 2 + 1, t => Clamp(Load(t) - 14 + 12 * Math.Sin(t / 6 + k * 2)));
        }
        Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Temperature, "Core Max", 0, t => 41 + Lag(Load, t, 20) * 0.42 + 2);
        Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Temperature, "Core Average", 1, t => 41 + Lag(Load, t, 20) * 0.42 - 3);
        for (var c = 1; c <= 8; c++)
        {
            var k = c;
            Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Temperature, $"CPU Core #{c}", c + 1, t => 40 + Lag(Load, t, 20) * 0.42 + Math.Sin(t / 9 + k));
        }
        Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Temperature, "CPU Package", 10, t => 42 + Lag(Load, t, 20) * 0.42);
        for (var c = 1; c <= 8; c++)
        {
            var k = c;
            Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Clock, $"CPU Core #{c}", c, t => 3600 + Load(t) * 11 + 40 * Math.Sin(t / 4 + k));
        }
        Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Power, "CPU Package", 0, t => 18 + Load(t) * 0.95);
        Add(DeviceKind.Cpu, "Cpu", CpuName, "/intelcpu/0", SensorKind.Power, "CPU Cores", 1, t => 10 + Load(t) * 0.8);

        const string g = "/gpu-nvidia/0";
        void G(SensorKind kind, string name, int index, Func<double, double?> wave) => Add(DeviceKind.Gpu, "GpuNvidia", GpuName, g, kind, name, index, wave);
        G(SensorKind.Temperature, "GPU Core", 0, t => 38 + Lag(Gpu, t, 30) * 0.36);
        G(SensorKind.Temperature, "GPU Hot Spot", 2, t => 47 + Lag(Gpu, t, 30) * 0.42);
        G(SensorKind.Temperature, "GPU Memory Junction", 3, t => 44 + Lag(Gpu, t, 30) * 0.38);
        G(SensorKind.Clock, "GPU Core", 0, t => 600 + Gpu(t) * 13);
        G(SensorKind.Fan, "GPU Fan 1", 1, t => Gpu(t) < 20 ? 0 : 900 + Lag(Gpu, t, 30) * 12);
        G(SensorKind.Fan, "GPU Fan 2", 2, t => Gpu(t) < 20 ? 0 : 900 + Lag(Gpu, t, 30) * 12);
        G(SensorKind.Control, "GPU Fan 1", 1, t => Gpu(t) < 20 ? 0 : 30 + Lag(Gpu, t, 30) * 0.4);
        G(SensorKind.Load, "GPU Core", 0, t => Clamp(Gpu(t)));
        G(SensorKind.Load, "GPU Memory Controller", 1, t => Clamp(Gpu(t) * 0.45));
        G(SensorKind.Load, "GPU Video Engine", 2, _ => 0);
        G(SensorKind.Load, "GPU Bus", 3, t => Clamp(Gpu(t) * 0.2));
        G(SensorKind.Voltage, "GPU Core Voltage", 0, t => 0.72 + Gpu(t) * 0.0032);
        G(SensorKind.SmallData, "GPU Memory Free", 0, t => 8192 - (1400 + Gpu(t) * 52));
        G(SensorKind.SmallData, "GPU Memory Used", 1, t => 1400 + Gpu(t) * 52);
        G(SensorKind.SmallData, "GPU Memory Total", 2, _ => 8192);
        G(SensorKind.Power, "GPU Package", 0, t => 28 + Gpu(t) * 2.4);
        G(SensorKind.Throughput, "GPU PCIe Rx", 0, t => 2e6 + Gpu(t) * 9e6);
        G(SensorKind.Throughput, "GPU PCIe Tx", 1, t => 1e6 + Gpu(t) * 1e6);

        Add(DeviceKind.Memory, "Memory", "Virtual Memory", "/vram", SensorKind.Data, "Memory Used", 2, t => 24 + Load(t) * 0.09);
        Add(DeviceKind.Memory, "Memory", "Virtual Memory", "/vram", SensorKind.Data, "Memory Available", 3, t => 40 - Load(t) * 0.09);
        Add(DeviceKind.Memory, "Memory", "Virtual Memory", "/vram", SensorKind.Load, "Memory", 1, t => (24 + Load(t) * 0.09) / 64 * 100);
        Add(DeviceKind.Memory, "Memory", "Total Memory", "/ram", SensorKind.Data, "Memory Used", 0, t => 13.2 + Load(t) * 0.07);
        Add(DeviceKind.Memory, "Memory", "Total Memory", "/ram", SensorKind.Data, "Memory Available", 1, t => 18.8 - Load(t) * 0.07);
        Add(DeviceKind.Memory, "Memory", "Total Memory", "/ram", SensorKind.Load, "Memory", 0, t => (13.2 + Load(t) * 0.07) / 32 * 100);

        if (withMotherboard)
        {
            const string sio = "/lpc/nct0000";
            var board = BoardName + " / Example Super I/O";
            void M(SensorKind kind, string name, int index, Func<double, double?> wave) => Add(DeviceKind.Motherboard, "SuperIO", board, sio, kind, name, index, wave);
            M(SensorKind.Voltage, "Vcore", 0, t => 0.92 + Load(t) * 0.0031);
            M(SensorKind.Voltage, "+12V", 1, t => 12.096 + 0.02 * Math.Sin(t / 11));
            M(SensorKind.Voltage, "+5V", 2, t => 5.04 + 0.01 * Math.Sin(t / 13));
            M(SensorKind.Voltage, "+3.3V", 3, t => 3.328 + 0.008 * Math.Sin(t / 17));
            M(SensorKind.Temperature, "Temperature #1", 1, t => 34 + Lag(Load, t, 60) * 0.08);
            M(SensorKind.Temperature, "Temperature #2", 2, t => 39 + Lag(Load, t, 60) * 0.12);
            M(SensorKind.Temperature, "Temperature #3", 3, _ => null);
            M(SensorKind.Fan, "Fan #1", 1, t => 780 + Lag(Load, t, 20) * 9);
            M(SensorKind.Fan, "Fan #2", 2, t => 640 + Lag(Load, t, 20) * 6);
            M(SensorKind.Fan, "Fan #3", 3, _ => 0);
            M(SensorKind.Control, "Fan #1", 1, t => 32 + Lag(Load, t, 20) * 0.5);
            M(SensorKind.Control, "Fan #2", 2, t => 30 + Lag(Load, t, 20) * 0.4);
        }

        void S(string hw, string id, SensorKind kind, string name, int index, Func<double, double?> wave) => Add(DeviceKind.Storage, "Storage", hw, id, kind, name, index, wave);
        S(Ssd, "/nvme/0", SensorKind.Temperature, "Temperature", 0, t => 41 + Lag(Gpu, t, 60) * 0.06);
        S(Ssd, "/nvme/0", SensorKind.Load, "Used Space", 0, _ => 63.4);
        S(Ssd, "/nvme/0", SensorKind.Level, "Remaining Life", 0, _ => 97);
        S(Ssd, "/nvme/0", SensorKind.Data, "Data Written", 0, t => 18432 + t * 0.002);
        S(Ssd, "/nvme/0", SensorKind.Data, "Data Read", 1, t => 22110 + t * 0.004);
        S(Ssd, "/nvme/0", SensorKind.Throughput, "Read Rate", 0, t => Math.Max(0, 4e6 + 9e7 * Math.Sin(t / 19)));
        S(Ssd, "/nvme/0", SensorKind.Throughput, "Write Rate", 1, t => Math.Max(0, 1e6 + 2e7 * Math.Sin(t / 23 + 1)));
        S(Hdd, "/hdd/1", SensorKind.Temperature, "Temperature", 0, _ => 33);
        S(Hdd, "/hdd/1", SensorKind.Load, "Used Space", 0, _ => 41.8);
    }

    private static double Clamp(double v) => Math.Clamp(v, 0, 100);

    private void Add(DeviceKind device, string hardwareType, string hardwareName, string hardwareId, SensorKind kind, string name, int index, Func<double, double?> wave)
    {
        var key = new SensorKey($"{hardwareId}/{kind.ToString().ToLowerInvariant()}/{index}");
        _infos.Add(new SensorInfo(key, device, hardwareName, hardwareId, kind, name, index)
        {
            HardwareType = hardwareType,
            LhmSensorType = kind.ToString(),
        });
        _waves[key] = wave;
    }

    public IReadOnlyList<SensorInfo> Sensors => _infos;

    public IReadOnlyList<DeviceStatus> Open() => [.. Enum.GetValues<DeviceKind>().Select(d => new DeviceStatus(d, true, null))];

    public SampleBatch Read(DateTime utcNow)
    {
        var t = (utcNow - _origin).TotalSeconds;
        return new SampleBatch(utcNow, _waves.ToDictionary(p => p.Key, p => p.Value(t)));
    }

    public IReadOnlyList<DeviceStatus> Rescan() => Open();

    public void Dispose()
    {
    }
}

public sealed class DemoStaticInfo : IStaticInfoSource
{
    public bool PawnIoInstalled { get; init; } = true;

    public StaticInfo Read() => new(
        [new CpuSpec(DemoSensorSource.CpuName, 8, 16, 3600, 4096, 16384)],
        [new GpuSpec(DemoSensorSource.GpuName, "32.0.15.0000", new DateTime(2026, 9, 1))],
        new BoardSpec("Example Inc.", "B000 GAMING", "1.0"),
        new BiosSpec("F12", new DateTime(2026, 3, 14)),
        [
            new MemoryModuleSpec("DIMM_A2", "BANK 1", 16L << 30, 3200, 3200, "Example Memory", "EX-D4-3200-16G"),
            new MemoryModuleSpec("DIMM_B2", "BANK 3", 16L << 30, 3200, 3200, "Example Memory", "EX-D4-3200-16G"),
        ],
        [
            new DiskSpec(DemoSensorSource.Ssd, 1_000_204_886_016, 17, "EX1A0000", 4),
            new DiskSpec(DemoSensorSource.Hdd, 4_000_787_030_016, 11, "0001", 3),
        ],
        new OsSpec("Microsoft Windows 11 Home", "10.0.26200", "26200"),
        new Dictionary<string, string>());

    public PawnIoState ReadPawnIo() => new(PawnIoInstalled, PawnIoInstalled ? "2.0.0" : null);
}

public sealed class DemoProcessSource : IProcessSource
{
    private int _calls;

    public IReadOnlyList<ProcessSample> Snapshot()
    {
        _calls++;
        // 2 秒おきに呼ばれる想定で、CPU 時間を進める(100 ns 単位)
        long T(double percentOf16) => (long)(_calls * 2 * 1e7 * 16 * percentOf16 / 100);
        return
        [
            new(0, "System Idle Process", T(60), 8 << 10),
            new(4, "System", T(0.4), 180L << 20),
            new(1200, "ExampleGame.exe", T(21.5), 5300L << 20),
            new(2210, "browser.exe", T(4.2), 1450L << 20),
            new(2214, "browser.exe", T(1.1), 620L << 20),
            new(3100, "voicechat.exe", T(2.6), 410L << 20),
            new(3555, "editor.exe", T(0.9), 880L << 20),
            new(4020, "RigSight.exe", T(0.3), 150L << 20),
            new(5001, "launcher.exe", T(0.2), 300L << 20),
        ];
    }
}
