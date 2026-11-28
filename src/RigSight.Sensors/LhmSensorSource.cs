// LibreHardwareMonitorLib からセンサーを読む唯一の入口。区分ごとに別の Computer を開き、1区分の失敗を他へ広げない。
// 値を読むだけで、制御の値を変える呼び出しは持たない。
using LibreHardwareMonitor.Hardware;
using RigSight.Core.Model;
using Serilog;

namespace RigSight.Sensors;

public sealed class LhmSensorSource : ISensorSource
{
    private const int MaxConsecutiveFailures = 10;

    private sealed class HardwareEntry(IHardware hardware, DeviceKind device, List<(SensorKey Key, ISensor Sensor)> sensors)
    {
        public IHardware Hardware { get; } = hardware;
        public DeviceKind Device { get; } = device;
        public List<(SensorKey Key, ISensor Sensor)> Sensors { get; } = sensors;
        public int Failures { get; set; }
        /// <summary>最後に Update を呼んだ時刻(間を空けて読む区分だけが使う)。</summary>
        public DateTime? UpdatedAt { get; set; }
        public bool Stopped => Failures >= MaxConsecutiveFailures;
    }

    /// <summary>ストレージを読み直す間隔。</summary>
    public static readonly TimeSpan StorageUpdateInterval = TimeSpan.FromSeconds(10);

    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<DeviceKind, Computer> _computers = [];
    private readonly List<HardwareEntry> _hardware = [];
    private readonly HashSet<string> _warnedTypes = [];
    private readonly HashSet<SensorKey> _seenKeys = [];
    private List<SensorInfo> _sensors = [];
    private List<DeviceStatus> _statuses = [];

    public LhmSensorSource(ILogger log) => _log = log;

    public IReadOnlyList<SensorInfo> Sensors => _sensors;
    public IReadOnlyList<DeviceStatus> Statuses => _statuses;

    /// <summary>10 回続けて失敗して読むのをやめたハードウェアの名前。</summary>
    public IReadOnlyList<string> StoppedHardware
    {
        get { lock (_gate) { return [.. _hardware.Where(h => h.Stopped).Select(h => h.Hardware.Name)]; } }
    }

    public IReadOnlyList<DeviceStatus> Open()
    {
        lock (_gate)
        {
            CloseAll();
            var statuses = new List<DeviceStatus>();
            var infos = new List<SensorInfo>();
            foreach (var device in Enum.GetValues<DeviceKind>())
            {
                try
                {
                    var computer = new Computer
                    {
                        IsCpuEnabled = device == DeviceKind.Cpu,
                        IsGpuEnabled = device == DeviceKind.Gpu,
                        IsMotherboardEnabled = device == DeviceKind.Motherboard,
                        IsMemoryEnabled = device == DeviceKind.Memory,
                        IsStorageEnabled = device == DeviceKind.Storage,
                    };
                    computer.Open();
                    _computers[device] = computer;
                    foreach (var hw in computer.Hardware)
                    {
                        Collect(hw, null, infos);
                    }
                    statuses.Add(new DeviceStatus(device, true, null));
                    _log.Information("区分 {Device} を開きました", device);
                }
#pragma warning disable CA1031 // 1区分の失敗を局所化する所(D-5)。全文を applog に書く
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    _log.Error(ex, "区分 {Device} を開けませんでした", device);
                    statuses.Add(new DeviceStatus(device, false, $"{ex.GetType().Name}: {FirstLine(ex.Message)}"));
                }
            }
            _sensors = infos;
            _statuses = statuses;
            return statuses;
        }
    }

    private void Collect(IHardware hw, string? parentName, List<SensorInfo> infos)
    {
        var typeName = hw.HardwareType.ToString();
        var device = MapDevice(typeName);
        var name = parentName is null ? hw.Name : $"{parentName} / {hw.Name}";
        if (device is null)
        {
            if (_warnedTypes.Add(typeName))
            {
                _log.Warning("知らない種類のハードウェア {Type}({Name})は読みません", typeName, hw.Name);
            }
        }
        else
        {
            // センサーの一覧は最初の Update の後でそろうハードウェアがある
            TryUpdate(hw);
            var list = new List<(SensorKey, ISensor)>();
            foreach (var s in hw.Sensors)
            {
                var key = new SensorKey(s.Identifier.ToString());
                var lhmType = s.SensorType.ToString();
                // 実物で、同じ Identifier を持つセンサーが2つ出る GPU があった。鍵は一意でなければならないので先の1つだけを使う
                if (!_seenKeys.Add(key))
                {
                    _log.Warning("Identifier {Key} が重複しています。{Name} は読みません", key.Identifier, s.Name);
                    continue;
                }
                list.Add((key, s));
                infos.Add(new SensorInfo(key, device.Value, name, hw.Identifier.ToString(), MapKind(lhmType), s.Name, s.Index)
                {
                    HardwareType = typeName,
                    LhmSensorType = lhmType,
                });
            }
            _hardware.Add(new HardwareEntry(hw, device.Value, list));
        }
        foreach (var sub in hw.SubHardware)
        {
            Collect(sub, name, infos);
        }
    }

    private void TryUpdate(IHardware hw)
    {
        try
        {
            hw.Update();
        }
#pragma warning disable CA1031 // 1ハードウェアの失敗を局所化する所(E-2)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Warning(ex, "{Name} の最初の更新に失敗しました", hw.Name);
        }
    }

    public SampleBatch Read(DateTime utcNow)
    {
        lock (_gate)
        {
            var values = new Dictionary<SensorKey, double?>(_sensors.Count);
            foreach (var entry in _hardware)
            {
                // ストレージの読み取りは重い(実機: 4 台で 1 回 370 ms)。値はゆっくりしか変わらないので、間を空けて読み、あいだは前の値を出す
                // ponytail: 間は固定の 10 秒。読み書きの速さを細かく見たくなったら、設定にするか速さだけ別に読む
                var skip = entry.Device == DeviceKind.Storage && entry.UpdatedAt is { } at
                    && utcNow >= at && utcNow - at < StorageUpdateInterval;
                if (!skip)
                {
                    entry.UpdatedAt = utcNow;
                }
                ReadEntry(entry, values, update: !skip);
            }
            return new SampleBatch(utcNow, values);
        }
    }

    /// <summary>1区分だけを更新する(採取用の所要時間の計測に使う)。</summary>
    public void UpdateDevice(DeviceKind device)
    {
        lock (_gate)
        {
            var sink = new Dictionary<SensorKey, double?>();
            foreach (var entry in _hardware.Where(h => h.Device == device))
            {
                ReadEntry(entry, sink);
            }
        }
    }

    private void ReadEntry(HardwareEntry entry, Dictionary<SensorKey, double?> values, bool update = true)
    {
        var ok = !update && !entry.Stopped && entry.Failures == 0;
        if (update && !entry.Stopped)
        {
            try
            {
                entry.Hardware.Update();
                entry.Failures = 0;
                ok = true;
            }
#pragma warning disable CA1031 // 1ハードウェアの失敗を局所化する所(E-2)
            catch (Exception ex)
#pragma warning restore CA1031
            {
                entry.Failures++;
                _log.Warning(ex, "{Name} の更新に失敗しました({Count} 回目)", entry.Hardware.Name, entry.Failures);
                if (entry.Stopped)
                {
                    _log.Error("{Name} は 10 回続けて失敗したため読むのをやめます(再スキャンで戻ります)", entry.Hardware.Name);
                }
            }
        }
        foreach (var (key, sensor) in entry.Sensors)
        {
            float? v = ok ? sensor.Value : null;
            values[key] = v is { } f && float.IsFinite(f) ? f : null;
        }
    }

    public IReadOnlyList<DeviceStatus> Rescan()
    {
        _log.Information("再スキャンします");
        return Open();
    }

    private void CloseAll()
    {
        foreach (var (device, computer) in _computers)
        {
            try
            {
                computer.Close();
            }
#pragma warning disable CA1031 // 閉じる失敗で他の区分を巻き込まない
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _log.Warning(ex, "区分 {Device} を閉じるときに失敗しました", device);
            }
        }
        _computers.Clear();
        _hardware.Clear();
        _seenKeys.Clear();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            CloseAll();
        }
    }

    public static DeviceKind? MapDevice(string hardwareType) => hardwareType switch
    {
        "Cpu" => DeviceKind.Cpu,
        "GpuNvidia" or "GpuAmd" or "GpuIntel" => DeviceKind.Gpu,
        "Motherboard" or "SuperIO" or "EmbeddedController" => DeviceKind.Motherboard,
        "Memory" => DeviceKind.Memory,
        "Storage" => DeviceKind.Storage,
        _ => null,
    };

    public static SensorKind MapKind(string sensorType) =>
        Enum.TryParse<SensorKind>(sensorType, out var kind) && kind != SensorKind.Other ? kind : SensorKind.Other;

    private static string FirstLine(string text)
    {
        var i = text.IndexOfAny(['\r', '\n']);
        return i < 0 ? text : text[..i];
    }
}
