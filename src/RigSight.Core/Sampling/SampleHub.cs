// 取得ループ(仕様書 D-3・FR-1〜4・6・7・E-3)。専用スレッドの PeriodicTimer で1回ずつ読み、合成の値を足して購読者へ配る。
// 所要時間の直近 60 回の p95 が間隔の 50% を超えたら「間に合わない」(間隔は変えない)。復帰の合図の後の2回は配らない。
// 試験は OpenNow と SampleOnce で、スレッドもタイマーも使わずに同じ処理を通す。
using System.Diagnostics;
using System.Globalization;
using RigSight.Core.Catalog;
using RigSight.Core.Fps;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using Serilog;

namespace RigSight.Core.Sampling;

public sealed record SamplingHealth(bool Late, double P95Ms, int IntervalMs)
{
    /// <summary>FR-3 のステータスバーの文。</summary>
    public string Message => string.Create(CultureInfo.InvariantCulture,
        $"取得が間に合っていません(p95 {P95Ms:F0} ms / 間隔 {IntervalMs} ms)");
}

public sealed class SampleHub : IDisposable
{
    /// <summary>p95 を出す回数。窓が埋まるまでは「間に合わない」にしない(起動直後の1回の遅さで帯を出さない)。</summary>
    public const int HealthWindow = 60;
    public const int SkipAfterResume = 2;

    private readonly ISensorSource _source;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly Lock _timerGate = new();
    private readonly Queue<double> _durations = new(HealthWindow + 1);
    private readonly CancellationTokenSource _cts = new();
    private Synthesizer _synthesizer = new([]);
    private FpsMeter? _fps;
    private bool _fpsShown;
    private Thread? _thread;
    private PeriodicTimer? _timer;
    private volatile int _intervalMs;
    private volatile bool _rescanRequested;
    private int _skip;
    private int _disposed;
    private volatile IReadOnlyList<DeviceStatus> _statuses = [];
    private volatile IReadOnlyList<SensorInfo> _sensors = [];
    private volatile SampleBatch? _latest;
    private volatile SamplingHealth _health;

    public SampleHub(ISensorSource source, IClock clock, ILogger log, int intervalMs)
    {
        CheckInterval(intervalMs);
        _source = source;
        _clock = clock;
        _log = log;
        _intervalMs = intervalMs;
        _health = new SamplingHealth(false, 0, intervalMs);
    }

    /// <summary>取得スレッド上。FR-7 で捨てる回は来ない。Values に合成の鍵も入る。</summary>
    public event Action<SampleBatch>? SampleArrived;

    /// <summary>Open・再スキャンの後。</summary>
    public event Action? SensorsChanged;

    /// <summary>間に合わない状態の始まりと終わり。</summary>
    public event Action<SamplingHealth>? HealthChanged;

    public IReadOnlyList<DeviceStatus> Statuses => _statuses;

    /// <summary>実物 + 1つの値になる合成。</summary>
    public IReadOnlyList<SensorInfo> Sensors => _sensors;

    public SampleBatch? Latest => _latest;

    public SamplingHealth Health => _health;

    public int IntervalMs => _intervalMs;

    /// <summary>専用スレッドで Open() してから取得のループを回す。</summary>
    public void Start()
    {
        if (_thread is not null)
        {
            throw new InvalidOperationException("取得のループはもう動いています");
        }
        _thread = new Thread(Run) { IsBackground = true, Name = "RigSight.Sampling" };
        _thread.Start();
    }

    /// <summary>FPS の計測をつなぐ(Start の前に1回)。オン・オフが変わったら、次の取得で一覧だけ作り直す(LHM の再スキャンはしない)。</summary>
    public void AttachFps(FpsMeter meter)
    {
        lock (_gate)
        {
            _fps = meter;
        }
    }

    /// <summary>次の取得から新しい間隔にする(リングバッファの作り直しは呼び側)。</summary>
    public void SetInterval(int ms)
    {
        CheckInterval(ms);
        _intervalMs = ms;
        lock (_timerGate)
        {
            _timer?.Period = TimeSpan.FromMilliseconds(ms);
        }
        _log.Information("取得間隔を {Interval} ms にしました", ms);
    }

    /// <summary>次の取得の前に、ループの中で再スキャンする。</summary>
    public void RequestRescan() => _rescanRequested = true;

    /// <summary>スリープ・休止からの復帰。次の2回の取得結果を捨てる。</summary>
    public void NotifyResumed()
    {
        Interlocked.Exchange(ref _skip, SkipAfterResume);
        _log.Information("復帰したため、次の {Count} 回の取得を捨てます", SkipAfterResume);
    }

    /// <summary>試験用: 同期で Open する(ループも最初にこれを呼ぶ)。</summary>
    public void OpenNow()
    {
        lock (_gate)
        {
            var statuses = _source.Open();
            foreach (var s in statuses.Where(s => !s.Opened))
            {
                _log.Error("区分 {Device} の取得に失敗しました: {Error}", s.Device, s.ErrorFirstLine);
            }
            _statuses = [.. statuses];
            RebuildSensors();
        }
        RaiseSensorsChanged();
    }

    /// <summary>試験用: 同期で1回取得する。所要時間を差し替えられる。</summary>
    public void SampleOnce(double? elapsedMsOverride = null) => Step(elapsedMsOverride);

    private void Run()
    {
        try
        {
            OpenNow();
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_intervalMs));
            lock (_timerGate)
            {
                _timer = timer;
            }
            do
            {
                SafeStep();
            }
            while (timer.WaitForNextTickAsync(_cts.Token).AsTask().GetAwaiter().GetResult());
        }
        catch (OperationCanceledException)
        {
            // Dispose で止めた
        }
#pragma warning disable CA1031 // 取得のスレッドの最上位。プロセスを落とさず applog に書く
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Fatal(ex, "取得のスレッドが止まりました");
        }
        finally
        {
            lock (_timerGate)
            {
                _timer = null;
            }
        }
    }

    private void SafeStep()
    {
        try
        {
            Step(null);
        }
#pragma warning disable CA1031 // 取得のループの最上位。1回の失敗でループを止めない(applog に書く)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Error(ex, "取得に失敗しました");
        }
    }

    private void Step(double? elapsedMsOverride)
    {
        SampleBatch? batch;
        SamplingHealth? changed;
        var rescanned = false;
        lock (_gate)
        {
            if (_rescanRequested)
            {
                _rescanRequested = false;
                _statuses = [.. _source.Rescan()];
                RebuildSensors();
                rescanned = true;
            }
            else if (_fps is { } fps && fps.Enabled != _fpsShown)
            {
                RebuildSensors();
                rescanned = true;
            }
            var started = Stopwatch.GetTimestamp();
            var raw = _source.Read(_clock.UtcNow);
            var elapsed = elapsedMsOverride ?? Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            _fps?.Collect(raw.UtcAt);
            if (TryConsumeSkip())
            {
                batch = null;
                changed = null;
            }
            else
            {
                var values = new Dictionary<SensorKey, double?>(raw.Values.Count + 3);
                foreach (var (key, value) in raw.Values)
                {
                    values[key] = value is { } v && double.IsFinite(v) ? v : null;
                }
                _synthesizer.AddTo(values);
                if (_fpsShown)
                {
                    _fps!.AddTo(values);
                }
                batch = new SampleBatch(raw.UtcAt, values);
                _latest = batch;
                changed = RecordDuration(elapsed);
            }
        }
        if (rescanned)
        {
            RaiseSensorsChanged();
        }
        if (batch is null)
        {
            _log.Debug("復帰の直後のため取得結果を捨てました");
            return;
        }
        if (changed is not null)
        {
            Raise(HealthChanged, changed);
        }
        Raise(SampleArrived, batch);
    }

    private bool TryConsumeSkip()
    {
        while (true)
        {
            var s = Volatile.Read(ref _skip);
            if (s <= 0)
            {
                return false;
            }
            if (Interlocked.CompareExchange(ref _skip, s - 1, s) == s)
            {
                return true;
            }
        }
    }

    /// <summary>所要時間を窓に足し、間に合わない状態が変わったら新しい状態を返す。</summary>
    private SamplingHealth? RecordDuration(double elapsedMs)
    {
        _durations.Enqueue(elapsedMs);
        while (_durations.Count > HealthWindow)
        {
            _durations.Dequeue();
        }
        var sorted = _durations.Order().ToArray();
        var p95 = sorted[(int)Math.Ceiling(0.95 * sorted.Length) - 1];
        var interval = _intervalMs;
        var late = sorted.Length >= HealthWindow && p95 > interval * 0.5;
        var wasLate = _health.Late;
        _health = new SamplingHealth(late, p95, interval);
        if (late == wasLate)
        {
            return null;
        }
        if (late)
        {
            _log.Warning("取得が間に合っていません(p95 {P95:F0} ms / 間隔 {Interval} ms)", p95, interval);
        }
        else
        {
            _log.Information("取得の遅れが戻りました(p95 {P95:F0} ms / 間隔 {Interval} ms)", p95, interval);
        }
        return _health;
    }

    private void RebuildSensors()
    {
        var real = _source.Sensors.ToArray();
        _synthesizer = new Synthesizer(real);
        _fpsShown = _fps is { Enabled: true };
        _sensors = [.. real, .. _synthesizer.Sensors, .. _fpsShown ? _fps!.Sensors : []];
    }

    private void RaiseSensorsChanged()
    {
        if (SensorsChanged is not { } handler)
        {
            return;
        }
        foreach (var d in handler.GetInvocationList())
        {
            try
            {
                ((Action)d)();
            }
#pragma warning disable CA1031 // 購読者の例外で取得のループを止めない(applog に書く)
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _log.Error(ex, "センサーの一覧の変更の購読者が例外を出しました");
            }
        }
    }

    private void Raise<T>(Action<T>? handler, T arg)
    {
        if (handler is null)
        {
            return;
        }
        foreach (var d in handler.GetInvocationList())
        {
            try
            {
                ((Action<T>)d)(arg);
            }
#pragma warning disable CA1031 // 購読者の例外で取得のループを止めない(applog に書く)
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _log.Error(ex, "取得の購読者が例外を出しました");
            }
        }
    }

    private static void CheckInterval(int ms)
    {
        if (!SamplingSettings.Allowed.Contains(ms))
        {
            throw new ArgumentOutOfRangeException(nameof(ms), ms, "取得間隔は 250 / 500 / 1000 / 2000 / 5000 ms のどれかです");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }
        _cts.Cancel();
        var thread = _thread;
        if (thread is null || thread == Thread.CurrentThread)
        {
            return;
        }
        if (thread.Join(TimeSpan.FromSeconds(10)))
        {
            _cts.Dispose();
        }
        else
        {
            _log.Warning("取得のスレッドが 10 秒で止まりませんでした");
        }
    }
}
