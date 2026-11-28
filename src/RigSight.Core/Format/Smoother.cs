// 表示用に値をならす(仕様書 FR-82・D-28・E-42)。直近 2 秒・5 秒の取得の平均で、値なしの取得は除いて平均する。
// 窓は取得の回数で数える(時刻で数えると時刻の変更で回数が変わるため)。アラートには使わない。
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Format;

public sealed class Smoother
{
    private readonly Dictionary<SensorKey, Queue<double?>> _windows = [];

    public Smoother(OverlaySmoothing mode, int intervalMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(intervalMs);
        var windowMs = mode switch
        {
            OverlaySmoothing.Avg2s => 2000,
            OverlaySmoothing.Avg5s => 5000,
            _ => 0,
        };
        Window = Math.Max(1, windowMs / intervalMs);
    }

    /// <summary>平均する取得の回数(なしは 1)。</summary>
    public int Window { get; }

    /// <summary>取得ごとに1回呼ぶ。窓の中が全部値なしなら null。</summary>
    public double? Push(SensorKey key, double? value)
    {
        if (!_windows.TryGetValue(key, out var window))
        {
            window = new Queue<double?>(Window + 1);
            _windows[key] = window;
        }
        window.Enqueue(value is { } v && double.IsFinite(v) ? v : null);
        while (window.Count > Window)
        {
            window.Dequeue();
        }
        double sum = 0;
        var n = 0;
        foreach (var x in window)
        {
            if (x is { } d)
            {
                sum += d;
                n++;
            }
        }
        return n == 0 ? null : sum / n;
    }

    public void Clear() => _windows.Clear();
}
