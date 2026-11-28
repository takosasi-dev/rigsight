// センサーごとの直近 600 秒の点と、起動(またはリセット)からの最小・最大・平均(仕様書 D-6・FR-4・FR-6・FR-11・FR-15)。
// 容量は ceil(600 秒 ÷ 取得間隔)。取得スレッドの Append と画面からの読み出しが同時に来てよいよう、1つの鍵で守る。
using RigSight.Core.Model;

namespace RigSight.Core.Sampling;

public readonly record struct SeriesPoint(DateTime UtcAt, double? Value);

public readonly record struct SensorStats(double Min, double Max, double Avg, long Count);

public sealed class RingBufferStore
{
    public const int WindowSeconds = 600;

    private sealed class Ring(int capacity)
    {
        public SeriesPoint[] Points = new SeriesPoint[capacity];
        public int Start;
        public int Count;

        public void Add(SeriesPoint p)
        {
            if (Count < Points.Length)
            {
                Points[(Start + Count) % Points.Length] = p;
                Count++;
            }
            else
            {
                Points[Start] = p;
                Start = (Start + 1) % Points.Length;
            }
        }
    }

    private sealed class Accum
    {
        public double Min = double.PositiveInfinity;
        public double Max = double.NegativeInfinity;
        public double Sum;
        public long Count;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<SensorKey, Ring> _rings = [];
    private readonly Dictionary<SensorKey, Accum> _stats = [];
    private int _intervalMs;

    public RingBufferStore(int intervalMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(intervalMs);
        _intervalMs = intervalMs;
        Capacity = CapacityFor(intervalMs);
    }

    /// <summary>センサーごとの点の数の上限。</summary>
    public int Capacity { get; private set; }

    public static int CapacityFor(int intervalMs) => (int)Math.Ceiling(WindowSeconds * 1000.0 / intervalMs);

    /// <summary>取得スレッドから。値なしも点(線の切れ目)として残し、最小・最大・平均には入れない。</summary>
    public void Append(SampleBatch batch)
    {
        lock (_gate)
        {
            foreach (var (key, raw) in batch.Values)
            {
                if (!_rings.TryGetValue(key, out var ring))
                {
                    ring = new Ring(Capacity);
                    _rings[key] = ring;
                }
                double? value = raw is { } v && double.IsFinite(v) ? v : null;
                ring.Add(new SeriesPoint(batch.UtcAt, value));
                if (value is { } d)
                {
                    if (!_stats.TryGetValue(key, out var acc))
                    {
                        acc = new Accum();
                        _stats[key] = acc;
                    }
                    acc.Min = Math.Min(acc.Min, d);
                    acc.Max = Math.Max(acc.Max, d);
                    acc.Sum += d;
                    acc.Count++;
                }
            }
        }
    }

    /// <summary>FR-4: 新しい容量で作り直し、それまでの点は捨てる。最小・最大・平均は残す(消すのは ResetStats)。</summary>
    public void Reset(int intervalMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(intervalMs);
        lock (_gate)
        {
            _intervalMs = intervalMs;
            Capacity = CapacityFor(intervalMs);
            _rings.Clear();
        }
    }

    /// <summary>FR-6: 再スキャンで消えたセンサーの点と統計を捨てる。</summary>
    public void KeepOnly(IEnumerable<SensorKey> alive)
    {
        var keep = alive.ToHashSet();
        lock (_gate)
        {
            foreach (var key in _rings.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                _rings.Remove(key);
            }
            foreach (var key in _stats.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                _stats.Remove(key);
            }
        }
    }

    /// <summary>直近 seconds 秒ぶん(取得の回数で数える)の点。古い順。</summary>
    public IReadOnlyList<SeriesPoint> Snapshot(SensorKey key, int seconds)
    {
        lock (_gate)
        {
            if (!_rings.TryGetValue(key, out var ring) || seconds <= 0)
            {
                return [];
            }
            var want = (int)Math.Min(ring.Count, Math.Ceiling(seconds * 1000.0 / _intervalMs));
            var result = new SeriesPoint[want];
            var first = ring.Start + ring.Count - want;
            for (var i = 0; i < want; i++)
            {
                result[i] = ring.Points[(first + i) % ring.Points.Length];
            }
            return result;
        }
    }

    /// <summary>値のあった取得が1回も無ければ null。</summary>
    public SensorStats? Stats(SensorKey key)
    {
        lock (_gate)
        {
            return _stats.TryGetValue(key, out var a) && a.Count > 0
                ? new SensorStats(a.Min, a.Max, a.Sum / a.Count, a.Count)
                : null;
        }
    }

    /// <summary>FR-15: 全センサーの最小・最大・平均をまとめて消す。</summary>
    public void ResetStats()
    {
        lock (_gate)
        {
            _stats.Clear();
        }
    }
}
