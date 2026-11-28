// Present の記録から、対象のプロセス(直近で最も多く出している物)を選び、FPS・下位 1%・フレーム時間を出す。
// 取得スレッドから Collect と AddTo を呼ぶ。プロセスの名前は IProcessSource の一覧から引き、ゲームのプロセスには触らない。
// 取得元の時計に「今」は無いので、届いた記録のいちばん新しい時刻を今とし、記録が止まったら IClock の差で値なしにする。
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using Serilog;

namespace RigSight.Core.Fps;

public sealed class FpsMeter
{
    public const double WindowMs = 1000;
    public const double LowWindowMs = 10_000;
    /// <summary>直近 1 秒にこれより少ない枚数しか出していないプロセスは、新しく対象にしない。</summary>
    public const int MinPresentsPerSecond = 5;
    /// <summary>別のプロセスがこの回数続けて上回ったら対象を替える(ばたつき防止)。</summary>
    public const int SwitchAfterSamples = 3;
    /// <summary>下位 1% を出すのに要るフレーム時間の数。</summary>
    public const int MinLowSamples = 100;
    /// <summary>1 つの層に溜める記録の上限(10 秒で 1000 fps を超える分は捨てる)。</summary>
    public const int MaxPerQueue = 10_000;
    public const string DwmName = "dwm.exe";
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan NamesMaxAge = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan NamesMinGap = TimeSpan.FromSeconds(1);

    private static readonly SensorKey CurrentKey = RoleIds.SyntheticKey(RoleIds.FpsCurrent);
    private static readonly SensorKey LowKey = RoleIds.SyntheticKey(RoleIds.FpsLow1);
    private static readonly SensorKey FrameTimeKey = RoleIds.SyntheticKey(RoleIds.FpsFrameTime);

    private readonly IPresentFeed _feed;
    private readonly IProcessSource _processes;
    private readonly ILogger _log;
    private readonly long _ownPid;
    private readonly List<PresentEvent> _buffer = [];
    private readonly Dictionary<int, Queue<double>[]> _tracks = [];
    private Dictionary<long, string> _names = [];
    private DateTime _namesAt = DateTime.MinValue;
    private volatile bool _enabled;
    private volatile string[] _excluded = [];
    private bool _started;
    private double _now = double.NegativeInfinity;
    private DateTime _lastAdvanceUtc;
    private int? _target;
    private int? _challenger;
    private int _streak;
    private double? _current, _low, _frameTime;
    private volatile string? _targetName;

    public FpsMeter(IPresentFeed feed, IProcessSource processes, ILogger log, long? ownPid = null)
    {
        _feed = feed;
        _processes = processes;
        _log = log;
        _ownPid = ownPid ?? Environment.ProcessId;
        Sensors = [Info(RoleIds.FpsCurrent), Info(RoleIds.FpsLow1), Info(RoleIds.FpsFrameTime)];
    }

    /// <summary>合成の3つ(rigsight:Fps.*)。一覧に出すのは Enabled の間だけ(SampleHub が決める)。</summary>
    public IReadOnlyList<SensorInfo> Sensors { get; }

    public bool Enabled => _enabled;

    public PresentFeedState State => _feed.State;

    public string? ErrorFirstLine => _feed.ErrorFirstLine;

    /// <summary>今の対象のプロセスの名前(exe の名前)。対象が無ければ null。</summary>
    public string? TargetName => _targetName;

    /// <summary>設定を当てる(どのスレッドからでもよい)。取得元を始める・止めるのは次の Collect。</summary>
    public void Configure(FpsSettings settings)
    {
        _excluded = [.. settings.ExcludedProcesses];
        _enabled = settings.Enabled;
    }

    /// <summary>届いた記録を読み、対象と値を決める(取得スレッド)。復帰の直後に捨てる回でも呼ぶ。</summary>
    public void Collect(DateTime utcNow)
    {
        if (!_enabled)
        {
            if (_started)
            {
                _feed.Stop();
                _started = false;
                Reset();
            }
            return;
        }
        if (!_started)
        {
            _started = true;
            _lastAdvanceUtc = utcNow;
            if (!_feed.Start())
            {
                _log.Warning("FPS の計測を始められませんでした: {Reason}", _feed.ErrorFirstLine);
            }
        }

        _buffer.Clear();
        _feed.Drain(_buffer);
        var before = _now;
        foreach (var e in _buffer)
        {
            if (!double.IsFinite(e.TimeMs))
            {
                continue;
            }
            if (!_tracks.TryGetValue(e.ProcessId, out var track))
            {
                _tracks[e.ProcessId] = track = [new(), new(), new()];
            }
            var q = track[(int)e.Runtime];
            q.Enqueue(e.TimeMs);
            if (q.Count > MaxPerQueue)
            {
                q.Dequeue();
            }
            _now = Math.Max(_now, e.TimeMs);
        }
        if (_now > before)
        {
            _lastAdvanceUtc = utcNow;
        }
        Trim();

        if (_tracks.Count == 0 || utcNow - _lastAdvanceUtc > StaleAfter)
        {
            Reset(keepTracks: true);
            return;
        }

        var counts = _tracks.ToDictionary(t => t.Key, t => CountIn(Chosen(t.Value), _now - WindowMs));
        RefreshNamesIfNeeded(utcNow, counts.Where(c => c.Value >= MinPresentsPerSecond).Select(c => c.Key));
        int? best = null;
        foreach (var (pid, n) in counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key))
        {
            if (n < MinPresentsPerSecond)
            {
                break;
            }
            if (IsEligible(pid))
            {
                best = pid;
                break;
            }
        }
        ChooseTarget(best);

        if (_target is { } target && _tracks.TryGetValue(target, out var mine))
        {
            var q = Chosen(mine);
            // 直近 1 秒の間隔の平均から出す(枚数で数えると窓の端で ±1 枚ゆれる)
            _frameTime = FrameMath.MeanInterval(q, _now - WindowMs);
            _current = _frameTime is { } ft && ft > 0 ? 1000.0 / ft : null;
            _low = FrameMath.Low1(q, _now - LowWindowMs, MinLowSamples);
            _targetName = _names.GetValueOrDefault(target);
        }
        else
        {
            ClearValues();
        }
    }

    /// <summary>最後の Collect で決めた値を足す。対象が無い間は3つとも null(0 にしない)。</summary>
    public void AddTo(Dictionary<SensorKey, double?> values)
    {
        values[CurrentKey] = _current;
        values[LowKey] = _low;
        values[FrameTimeKey] = _frameTime;
    }

    private void ChooseTarget(int? best)
    {
        if (_target is { } t && !IsEligible(t))
        {
            _target = null; // 消えた・対象にしない名前になった: すぐ替える
        }
        if (_target is null || best == _target)
        {
            _target ??= best;
            _challenger = null;
            _streak = 0;
            return;
        }
        if (_challenger == best && _streak > 0)
        {
            _streak++;
        }
        else
        {
            _challenger = best;
            _streak = 1;
        }
        if (_streak >= SwitchAfterSamples)
        {
            _target = best;
            _challenger = null;
            _streak = 0;
        }
    }

    private bool IsEligible(int pid)
    {
        if (pid == _ownPid || !_tracks.ContainsKey(pid) || !_names.TryGetValue(pid, out var name))
        {
            return false;
        }
        return !Matches(name, DwmName) && !_excluded.Any(x => Matches(name, x));
    }

    /// <summary>exe の名前の一致(大文字小文字は区別しない。設定に .exe が無ければ付けても比べる)。</summary>
    public static bool Matches(string name, string entry) =>
        name.Equals(entry, StringComparison.OrdinalIgnoreCase)
        || (!entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.Equals(entry + ".exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>名前の分からない番号が候補にいる時(1 秒に 1 回まで)と、10 秒ごとに一覧を読み直す。</summary>
    private void RefreshNamesIfNeeded(DateTime utcNow, IEnumerable<int> candidates)
    {
        var age = utcNow - _namesAt;
        if (age < NamesMaxAge && (age < NamesMinGap || candidates.All(p => _names.ContainsKey(p))))
        {
            return;
        }
        _namesAt = utcNow;
        try
        {
            _names = _processes.Snapshot().GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => g.First().Name);
        }
        catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException or OutOfMemoryException)
        {
            _log.Warning(ex, "FPS の対象の名前を読めませんでした");
        }
    }

    /// <summary>同じ1枚を2回数えないよう、層を1つだけ選ぶ: DXGI か D3D9 の記録があれば多い方、無ければ Kernel。</summary>
    private static Queue<double> Chosen(Queue<double>[] track)
    {
        var dxgi = track[(int)PresentRuntime.Dxgi];
        var d3d9 = track[(int)PresentRuntime.D3D9];
        if (dxgi.Count == 0 && d3d9.Count == 0)
        {
            return track[(int)PresentRuntime.Kernel];
        }
        return d3d9.Count > dxgi.Count ? d3d9 : dxgi;
    }

    private static int CountIn(Queue<double> q, double from) => q.Count(t => t > from);

    private void Trim()
    {
        var from = _now - LowWindowMs;
        foreach (var (pid, track) in _tracks.ToList())
        {
            foreach (var q in track)
            {
                while (q.Count > 0 && q.Peek() <= from)
                {
                    q.Dequeue();
                }
            }
            if (track.All(q => q.Count == 0))
            {
                _tracks.Remove(pid);
            }
        }
    }

    private void Reset(bool keepTracks = false)
    {
        if (!keepTracks)
        {
            _tracks.Clear();
            _now = double.NegativeInfinity;
        }
        _target = null;
        _challenger = null;
        _streak = 0;
        ClearValues();
    }

    private void ClearValues()
    {
        _current = _low = _frameTime = null;
        _targetName = null;
    }

    private static SensorInfo Info(string roleId)
    {
        var role = Roles.Find(roleId)!;
        return new SensorInfo(RoleIds.SyntheticKey(roleId), role.Device, Synthesizer.HardwareName, Synthesizer.HardwareIdentifier, role.Kind, role.Label, 0)
        {
            LhmSensorType = role.Kind.ToString(),
        };
    }
}

/// <summary>フレームの時刻の列からの計算(純粋)。</summary>
public static class FrameMath
{
    /// <summary>from より後の記録どうしの間隔の平均(ms)。間隔が1つも無ければ null。</summary>
    public static double? MeanInterval(IEnumerable<double> times, double from)
    {
        var intervals = Intervals(times, from);
        return intervals.Count == 0 ? null : intervals.Average();
    }

    /// <summary>from より後の間隔の 99 パーセンタイル(順位で選ぶ)から出した FPS。間隔が minSamples 未満なら null。</summary>
    public static double? Low1(IEnumerable<double> times, double from, int minSamples)
    {
        var intervals = Intervals(times, from);
        if (intervals.Count < minSamples)
        {
            return null;
        }
        intervals.Sort();
        var p99 = intervals[(int)Math.Ceiling(0.99 * intervals.Count) - 1];
        return p99 > 0 ? 1000.0 / p99 : null;
    }

    private static List<double> Intervals(IEnumerable<double> times, double from)
    {
        var list = new List<double>();
        double? prev = null;
        foreach (var t in times)
        {
            if (t <= from)
            {
                continue;
            }
            if (prev is { } p && t >= p)
            {
                list.Add(t - p);
            }
            prev = t;
        }
        return list;
    }
}
