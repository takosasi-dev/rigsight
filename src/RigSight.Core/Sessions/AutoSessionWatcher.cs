// 自動セッション(FR-90): GPU のどれかの使用率がしきい値以上の状態が続いたら始め、その GPU が下がった状態が続いたら終える。
// GPU の使用率だけを見て、プロセスや前面のウィンドウは見ない(D-31)。始める・終えるのは SessionRecorder に任せる。
// 取得の間が大きく空いた(スリープ)ら、続いた秒数を数え直す(E-46)。
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Sessions;

public sealed class AutoSessionWatcher(SessionRecorder recorder)
{
    /// <summary>取得の間がこれより空いたら、スリープなどで取得が無かったとみなす(取得間隔の最大 5 秒の 3 倍)。</summary>
    public static readonly TimeSpan GapReset = TimeSpan.FromSeconds(15);

    private readonly object _gate = new();
    private readonly Dictionary<string, DateTime> _highSince = new(StringComparer.Ordinal);
    private AutoSessionSettings _settings = new();
    private DateTime? _lastAt;
    private Guid? _ourSession;
    private string? _activeGpu;
    private DateTime? _lowSince;

    /// <summary>始めの条件を満たした GPU の HardwareIdentifier(自動のセッションの記録中だけ)。</summary>
    public string? ActiveGpu => _activeGpu;

    public void Configure(AutoSessionSettings settings)
    {
        lock (_gate)
        {
            _settings = new AutoSessionSettings
            {
                Enabled = settings.Enabled,
                StartLoadPct = settings.StartLoadPct,
                StartSeconds = settings.StartSeconds,
                EndLoadPct = settings.EndLoadPct,
                EndSeconds = settings.EndSeconds,
            };
        }
    }

    /// <summary>取得スレッドから。SessionRecorder.OnSample の後に呼ぶ。</summary>
    public void OnSample(SampleBatch batch, ISensorDirectory directory)
    {
        lock (_gate)
        {
            var at = batch.UtcAt;
            if (_lastAt is { } last && at - last > GapReset)
            {
                _highSince.Clear();
                _lowSince = null;
            }
            _lastAt = at;

            var active = recorder.Active;
            if (_ourSession is { } ours && active?.Id != ours)
            {
                // 手動の開始・12 時間などで、こちらの知らない所で終わった
                ForgetSession();
            }
            if (!_settings.Enabled)
            {
                _highSince.Clear();
                return;
            }
            var gpus = GpuReadings.Read(directory, batch);
            if (active is null)
            {
                Watch(gpus, at);
            }
            else
            {
                _highSince.Clear();
                if (active.IsAuto && _ourSession == active.Id)
                {
                    WatchEnd(gpus, at);
                }
            }
        }
    }

    private void Watch(List<GpuReading> gpus, DateTime at)
    {
        foreach (var g in gpus)
        {
            if (g.LoadPct is { } load && load >= _settings.StartLoadPct)
            {
                var since = _highSince.TryGetValue(g.HardwareIdentifier, out var s) ? s : _highSince[g.HardwareIdentifier] = at;
                if (at - since >= TimeSpan.FromSeconds(_settings.StartSeconds) && recorder.Start(null, isAuto: true))
                {
                    _ourSession = recorder.Active is { IsAuto: true } started ? started.Id : null;
                    _activeGpu = g.HardwareIdentifier;
                    _highSince.Clear();
                    return;
                }
            }
            else
            {
                _highSince.Remove(g.HardwareIdentifier);
            }
        }
    }

    private void WatchEnd(List<GpuReading> gpus, DateTime at)
    {
        var load = gpus.FirstOrDefault(g => g.HardwareIdentifier == _activeGpu)?.LoadPct;
        if (load is { } l && l < _settings.EndLoadPct)
        {
            _lowSince ??= at;
            if (at - _lowSince >= TimeSpan.FromSeconds(_settings.EndSeconds))
            {
                ForgetSession();
                recorder.Stop(SessionEndReason.AutoEnd);
            }
        }
        else
        {
            _lowSince = null;
        }
    }

    private void ForgetSession()
    {
        _ourSession = null;
        _activeGpu = null;
        _lowSince = null;
    }
}
