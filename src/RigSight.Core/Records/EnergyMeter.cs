// 電力量の目安の積算(FR-69・E-37・9.16 の energy.json、400 日分)。CPU と GPU の電力 W × 前の取得からの時間を日ごとに足す。
// 取得のスレッド(OnSample)と画面のスレッド(Today など)から呼ばれるのでロックで守る。保存は 60 秒ごとと Flush。
using RigSight.Core.Infra;
using RigSight.Core.Model;
using Serilog;

namespace RigSight.Core.Records;

/// <summary>energy.json の1行。Date はローカルの日付。</summary>
public sealed record EnergyDay(DateOnly Date, double CpuWh, double GpuWh);

public readonly record struct EnergyTotals(double CpuKwh, double GpuKwh)
{
    public double TotalKwh => CpuKwh + GpuKwh;
}

public sealed class EnergyMeter
{
    public const int MaxDays = 400;
    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(60);

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly SortedDictionary<DateOnly, (double Cpu, double Gpu)> _days = [];
    private readonly List<string> _renamed = [];
    private DateTime? _lastAtUtc;
    private DateTime _lastSaveUtc;
    private int _intervalMs = 1000;

    public EnergyMeter(AppPaths paths, IClock clock, ILogger log)
    {
        _path = paths.EnergyFile;
        _clock = clock;
        _log = log;
        foreach (var d in RecordFile.LoadList<EnergyDay>(_path, clock, log, _renamed))
        {
            _days[d.Date] = (d.CpuWh, d.GpuWh);
        }
        _lastSaveUtc = clock.UtcNow;
    }

    public IReadOnlyList<string> RenamedBrokenFiles => _renamed;

    /// <summary>今の取得間隔。前の取得との差がこの 3 倍を超えた回は足さない。</summary>
    public int IntervalMs
    {
        get => Volatile.Read(ref _intervalMs);
        set => Volatile.Write(ref _intervalMs, value);
    }

    /// <summary>取得のスレッドから。鍵が null か値なしの電力は足さない。日付は取得の時刻のローカルの日付(E-37)。</summary>
    public void OnSample(SampleBatch batch, SensorKey? cpuPower, SensorKey? gpuPower)
    {
        lock (_gate)
        {
            var previous = _lastAtUtc;
            _lastAtUtc = batch.UtcAt;
            if (previous is { } p)
            {
                var dt = batch.UtcAt - p;
                if (dt > TimeSpan.Zero && dt.TotalMilliseconds <= 3.0 * IntervalMs)
                {
                    var hours = dt.TotalHours;
                    var cpuW = ValueOf(batch, cpuPower);
                    var gpuW = ValueOf(batch, gpuPower);
                    if (cpuW is not null || gpuW is not null)
                    {
                        var date = DateOnly.FromDateTime(batch.UtcAt.ToLocalTime());
                        var (cpu, gpu) = _days.GetValueOrDefault(date);
                        _days[date] = (cpu + (cpuW ?? 0) * hours, gpu + (gpuW ?? 0) * hours);
                    }
                }
            }
            if (_clock.UtcNow - _lastSaveUtc >= SaveEvery)
            {
                SaveLocked();
            }
        }
    }

    public void Flush()
    {
        lock (_gate)
        {
            SaveLocked();
        }
    }

    public EnergyTotals ForDate(DateOnly date)
    {
        lock (_gate)
        {
            var (cpu, gpu) = _days.GetValueOrDefault(date);
            return new EnergyTotals(cpu / 1000, gpu / 1000);
        }
    }

    public EnergyTotals Today() => ForDate(LocalToday());

    public EnergyTotals ThisMonth()
    {
        var today = LocalToday();
        lock (_gate)
        {
            double cpu = 0, gpu = 0;
            foreach (var (date, wh) in _days)
            {
                if (date.Year == today.Year && date.Month == today.Month)
                {
                    cpu += wh.Cpu;
                    gpu += wh.Gpu;
                }
            }
            return new EnergyTotals(cpu / 1000, gpu / 1000);
        }
    }

    /// <summary>金額(円)。単価が null なら金額を出さない(FR-69)。</summary>
    public static double? Cost(double kwh, double? pricePerKwh) => pricePerKwh is { } price ? kwh * price : null;

    private DateOnly LocalToday() => DateOnly.FromDateTime(_clock.UtcNow.ToLocalTime());

    private static double? ValueOf(SampleBatch batch, SensorKey? key) =>
        key is { } k && batch.Values.TryGetValue(k, out var v) ? v : null;

    private void SaveLocked()
    {
        if (_days.Count > MaxDays)
        {
            var removed = _days.Keys.Take(_days.Count - MaxDays).ToList();
            foreach (var d in removed)
            {
                _days.Remove(d);
            }
            _log.Information("energy.json の上限 {Max} 日を超えたため古い {Removed} 日を消しました", MaxDays, removed.Count);
        }
        RecordFile.TrySave(_path, _days.Select(kv => new EnergyDay(kv.Key, kv.Value.Cpu, kv.Value.Gpu)).ToList(), _log);
        _lastSaveUtc = _clock.UtcNow;
    }
}
