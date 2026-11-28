// アラートのルールを取得のたびに仕様書 9.8 の状態機械で評価し、発報の一覧・ルールごとの状態・色の帯の基準を出す。
// 評価は取得スレッド、状態の読み出しは画面のスレッドなので、中身は錠で守り、外へは不変の写しを出す。
// 必ず生の値で評価する(D-28)。値なしは 0 にせず「値なし」として扱う(INV-6)。
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Alerts;

/// <summary>画面に出す状態(FR-32)。</summary>
public enum AlertState { Normal, Pending, Firing, NoValue, SensorMissing, Disabled }

public sealed record AlertRuleStatus(Guid RuleId, AlertState State, DateTime? LastFiredUtc);

/// <summary>その取得で発報中に移ったルール。Notify が false なら cooldown の内で、通知しない。</summary>
public sealed record AlertFiring(Guid RuleId, SensorKey Key, string DisplayName, double Value, bool Notify, string Title, string Body)
{
    /// <summary>発報した取得の時刻(UTC)。</summary>
    public DateTime AtUtc { get; init; }
    public Comparison Comparison { get; init; }
    public double Threshold { get; init; }
    /// <summary>センサーの種類(単位と桁に使う)。分からなければ null。</summary>
    public SensorKind? Kind { get; init; }
}

public enum AlertLevel { None, Amber, Red }

/// <summary>色の帯の基準(FR-61・FR-79)。有効なルール1つ分。</summary>
public sealed record AlertBand(Guid RuleId, Comparison Comparison, double Threshold, double Clear)
{
    public AlertLevel LevelOf(double value) => Comparison == Comparison.GreaterOrEqual
        ? value >= Threshold ? AlertLevel.Red : value >= Clear ? AlertLevel.Amber : AlertLevel.None
        : value <= Threshold ? AlertLevel.Red : value <= Clear ? AlertLevel.Amber : AlertLevel.None;
}

public sealed class AlertEngine
{
    /// <summary>値なしがこれだけ続いたら、表示を「値なし」にする。</summary>
    public static readonly TimeSpan NoValueAfter = TimeSpan.FromSeconds(60);

    private enum Phase { Normal, Pending, Firing }

    private sealed class RuleState(Guid id)
    {
        public Guid Id { get; } = id;
        public bool Enabled;
        public Comparison Comparison;
        public double Threshold;
        public double Clear;
        public int SustainSeconds;
        public int CooldownSeconds;
        public SensorKey? Key;
        public SensorKind? Kind;
        public Phase Phase;
        public DateTime? PendingSince;
        public DateTime? ClearSince;
        public DateTime? MissingSince;
        public DateTime? LastFired;

        public void Reset()
        {
            Phase = Phase.Normal;
            PendingSince = null;
            ClearSince = null;
            MissingSince = null;
        }
    }

    private readonly object _gate = new();
    private List<RuleState> _rules = [];
    private ISensorDirectory? _directory;
    private DateTime? _lastAt;

    private volatile IReadOnlyList<AlertRuleStatus> _statuses = [];
    private volatile IReadOnlyDictionary<SensorKey, IReadOnlyList<AlertBand>> _bands = new Dictionary<SensorKey, IReadOnlyList<AlertBand>>();
    private volatile bool _anyFiring;
    private volatile bool _hot;

    /// <summary>ルールごとの状態(設定の並び順)。</summary>
    public IReadOnlyList<AlertRuleStatus> Statuses => _statuses;

    /// <summary>センサーの鍵ごとの、有効なルールの色の帯の基準。</summary>
    public IReadOnlyDictionary<SensorKey, IReadOnlyList<AlertBand>> Bands => _bands;

    /// <summary>発報中のルールが1つでもあるか(トレイのアイコンの色)。値なしの表示中でも、発報中のままなら true。</summary>
    public bool AnyFiring => _anyFiring;

    /// <summary>直前の取得で、有効な温度の「以上」のルールのどれかがしきい値以上だったか(9.18 の t)。</summary>
    public bool Hot => _hot;

    /// <summary>
    /// ルールを入れ替える。同じ id の状態は引き継ぐ。無効にした・センサーの鍵が変わった・見つからなくなったルールは正常から数え直す
    /// (最後の発報の時刻は残す)。再スキャンや別名の変更で directory が作り直されたときも呼ぶ。
    /// </summary>
    public void Configure(IReadOnlyList<AlertRule> rules, ISensorDirectory directory)
    {
        lock (_gate)
        {
            var old = new Dictionary<Guid, RuleState>();
            foreach (var r in _rules)
            {
                old.TryAdd(r.Id, r);
            }
            var next = new List<RuleState>(rules.Count);
            var used = new HashSet<Guid>();
            foreach (var rule in rules)
            {
                // E-15 で同じ条件のルールは許すが、同じ id が2つ来たら2つ目は新しい状態にする
                var st = used.Add(rule.Id) && old.TryGetValue(rule.Id, out var o) ? o : new RuleState(rule.Id);
                var key = directory.Resolve(rule.Sensor);
                if (!rule.Enabled || key is null || st.Key != key)
                {
                    st.Reset();
                }
                st.Enabled = rule.Enabled;
                st.Comparison = rule.Comparison;
                st.Threshold = rule.Threshold;
                st.Clear = rule.Clear;
                st.SustainSeconds = rule.SustainSeconds;
                st.CooldownSeconds = rule.CooldownSeconds;
                st.Key = key;
                st.Kind = key is { } k ? directory.Find(k)?.Kind : null;
                next.Add(st);
            }
            _rules = next;
            _directory = directory;
            _bands = _rules
                .Where(st => st.Enabled && st.Key is not null)
                .GroupBy(st => st.Key!.Value)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<AlertBand>)[.. g.Select(st => new AlertBand(st.Id, st.Comparison, st.Threshold, st.Clear))]);
            Publish();
        }
    }

    /// <summary>取得スレッドから。この取得で発報中に移ったルールの一覧を返す。</summary>
    public IReadOnlyList<AlertFiring> Evaluate(SampleBatch batch)
    {
        lock (_gate)
        {
            var at = batch.UtcAt;
            var firings = new List<AlertFiring>();
            var hot = false;
            foreach (var st in _rules)
            {
                if (!st.Enabled || st.Key is not { } key)
                {
                    continue;
                }
                var v = batch.Values.GetValueOrDefault(key);
                Step(st, key, v, at, firings);
                if (st.Kind == SensorKind.Temperature && st.Comparison == Comparison.GreaterOrEqual && v >= st.Threshold)
                {
                    hot = true;
                }
            }
            _hot = hot;
            _lastAt = at;
            Publish();
            return firings;
        }
    }

    /// <summary>FR-79 の値の色。有効なルールが無ければ None。同じ鍵に複数のルールがあれば強い方。</summary>
    public AlertLevel LevelFor(SensorKey key, double? value)
    {
        if (value is not { } v || !_bands.TryGetValue(key, out var bands))
        {
            return AlertLevel.None;
        }
        return bands.Max(b => b.LevelOf(v));
    }

    private void Step(RuleState st, SensorKey key, double? value, DateTime at, List<AlertFiring> firings)
    {
        if (value is not { } v)
        {
            st.MissingSince ??= at;
            if (st.Phase == Phase.Pending)
            {
                st.Phase = Phase.Normal;
                st.PendingSince = null;
            }
            st.ClearSince = null;
            return;
        }
        st.MissingSince = null;
        var ge = st.Comparison == Comparison.GreaterOrEqual;
        var meets = ge ? v >= st.Threshold : v <= st.Threshold;
        var sustain = TimeSpan.FromSeconds(st.SustainSeconds);

        if (st.Phase == Phase.Normal)
        {
            if (!meets)
            {
                return;
            }
            st.Phase = Phase.Pending;
            st.PendingSince = at;
        }
        if (st.Phase == Phase.Pending)
        {
            if (!meets)
            {
                st.Phase = Phase.Normal;
                st.PendingSince = null;
            }
            else if (at - st.PendingSince >= sustain)
            {
                Fire(st, key, v, at, firings);
            }
            return;
        }
        // 発報中
        var clears = ge ? v <= st.Clear : v >= st.Clear;
        if (!clears)
        {
            st.ClearSince = null;
            return;
        }
        st.ClearSince ??= at;
        if (at - st.ClearSince >= sustain)
        {
            st.Phase = Phase.Normal;
            st.ClearSince = null;
        }
    }

    private void Fire(RuleState st, SensorKey key, double v, DateTime at, List<AlertFiring> firings)
    {
        st.Phase = Phase.Firing;
        st.PendingSince = null;
        st.ClearSince = null;
        // 一度も発報していなければ cooldown はたったとみなす
        var notify = st.LastFired is not { } last || at - last >= TimeSpan.FromSeconds(st.CooldownSeconds);
        if (notify)
        {
            st.LastFired = at;
        }
        var name = _directory?.DisplayName(key) ?? key.Identifier;
        firings.Add(new AlertFiring(st.Id, key, name, v, notify, AlertText.Title,
            AlertText.Body(name, st.Comparison, st.Threshold, st.SustainSeconds, v, st.Kind))
        {
            AtUtc = at,
            Comparison = st.Comparison,
            Threshold = st.Threshold,
            Kind = st.Kind,
        });
    }

    private void Publish()
    {
        _statuses = [.. _rules.Select(st => new AlertRuleStatus(st.Id, DisplayState(st), st.LastFired))];
        _anyFiring = _rules.Any(st => st.Enabled && st.Key is not null && st.Phase == Phase.Firing);
    }

    private AlertState DisplayState(RuleState st)
    {
        if (!st.Enabled)
        {
            return AlertState.Disabled;
        }
        if (st.Key is null)
        {
            return AlertState.SensorMissing;
        }
        if (st.MissingSince is { } since && _lastAt is { } now && now - since >= NoValueAfter)
        {
            return AlertState.NoValue;
        }
        return st.Phase switch
        {
            Phase.Pending => AlertState.Pending,
            Phase.Firing => AlertState.Firing,
            _ => AlertState.Normal,
        };
    }
}
