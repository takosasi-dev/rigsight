// セッションの開始・終了・12 時間の上限と、取得ごとの値の最小・最大・平均と診断の計数を持ち、sessions.json に保存する。
// 取得スレッド(OnSample)と画面のスレッド(Start・Stop・一覧)の両方から呼ばれるので、中身は1つの錠で守り、外へは不変の写しを出す。
// 5 分未満で終わった自動のセッションは、終わり方に関係なく保存しない(FR-90)。記録中は session-active.json の印を置き、次の起動で異常終了を知る(E-34)。
using System.Globalization;
using System.Text.Json;
using RigSight.Core.Catalog;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using Serilog;

namespace RigSight.Core.Sessions;

public enum SessionEndReason { Manual, AutoEnd, Timeout, AppExit }

public sealed record SessionValueStats(double Min, double Max, double Avg, long Count);

public sealed record SessionGpu(string HardwareIdentifier, string Name);

/// <summary>sessions.json の1件(仕様書 9.16)。Values の鍵は役割の ID。</summary>
public sealed record SessionRecord
{
    public Guid Id { get; init; }
    public string Name { get; init; } = "";
    public bool IsAuto { get; init; }
    public DateTime StartedAtUtc { get; init; }
    public DateTime EndedAtUtc { get; init; }
    public SessionEndReason EndReason { get; init; }
    public IReadOnlyDictionary<string, SessionValueStats> Values { get; init; } = new Dictionary<string, SessionValueStats>();
    public double BatteryRatio { get; init; }
    public SessionGpu? Gpu { get; init; }
    public DiagCounts DiagCounts { get; init; } = DiagCounts.Empty;
    /// <summary>当たった判定。取得が 60 回未満なら null。</summary>
    public IReadOnlyList<DiagnosisRule>? Diagnosis { get; init; }
    /// <summary>FPS の対象だったプロセスの名前(いちばん長く対象だった物)。測っていなければ null。FPS の値は Values の Fps.*。</summary>
    public string? FpsProcess { get; init; }
}

public sealed record ActiveSession(Guid Id, string Name, bool IsAuto, DateTime StartedAtUtc);

/// <summary>記録中の印(session-active.json)の中身。</summary>
public sealed record SessionMark(string Name, DateTime StartedAtUtc);

/// <param name="Saved">保存した記録。5 分未満の自動のセッションは null。</param>
public sealed record SessionEnded(ActiveSession Session, SessionEndReason Reason, SessionRecord? Saved);

public sealed class SessionRecorder
{
    public const int MaxNameLength = 30;
    public const int MaxSessions = 500;
    public const string AutoNamePrefix = "自動 ";
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(12);
    public static readonly TimeSpan MinAutoDuration = TimeSpan.FromMinutes(5);

    private static readonly SensorKey MaxCoreLoadKey = RoleIds.SyntheticKey(RoleIds.CpuMaxCoreLoad);

    private readonly object _gate = new();
    private readonly AppPaths _paths;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly List<SessionRecord> _sessions;
    private volatile IReadOnlyList<SessionRecord> _sessionsView;
    private Running? _running;
    private volatile ActiveSession? _active;

    public SessionRecorder(AppPaths paths, IClock clock, ILogger log)
    {
        _paths = paths;
        _clock = clock;
        _log = log;
        var loaded = JsonFile.Load<List<SessionRecord>>(paths.SessionsFile, clock, () => [], l => l.All(s => s is not null));
        foreach (var w in loaded.Warnings)
        {
            _log.Warning("{Warning}", w);
        }
        BrokenRenamedTo = loaded.BrokenRenamedTo;
        _sessions = loaded.Value;
        _sessionsView = [.. _sessions];
        Abandoned = ReadLeftoverMark();
    }

    /// <summary>読み込みで壊れていたファイルの改名先(トレイで1回知らせる)。</summary>
    public string? BrokenRenamedTo { get; }

    /// <summary>前回、記録中のまま保存されずに終わったセッション(起動の時に印が残っていた)。無ければ null。</summary>
    public SessionMark? Abandoned { get; }

    /// <summary>applog とトレイの通知の文。</summary>
    public static string AbandonedText(SessionMark mark) =>
        $"前回、記録中のセッション「{mark.Name}」(開始 {mark.StartedAtUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture)})が保存されずに終わりました";

    /// <summary>保存したセッション(古い順)。</summary>
    public IReadOnlyList<SessionRecord> Sessions => _sessionsView;

    /// <summary>記録中のセッション。無ければ null。</summary>
    public ActiveSession? Active => _active;

    public TimeSpan? Elapsed => _active is { } a ? _clock.UtcNow - a.StartedAtUtc : null;

    /// <summary>終わったとき(手動・自動・12 時間・終了)。呼んだスレッドで、錠の外から呼ぶ。</summary>
    public event Action<SessionEnded>? Ended;

    public static bool IsValidName(string name) =>
        name.Length is >= 1 and <= MaxNameLength && !string.IsNullOrWhiteSpace(name) && !name.Any(char.IsControl);

    public static string DefaultName(DateTime startedUtc, bool isAuto)
    {
        var stamp = startedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return isAuto ? AutoNamePrefix + stamp : stamp;
    }

    /// <summary>
    /// 始める。name が null か空白なら既定の名前。手動で始めたとき自動のセッションが記録中なら、それを終えてから始める。
    /// それ以外で記録中なら始めずに false。
    /// </summary>
    public bool Start(string? name, bool isAuto)
    {
        if (!string.IsNullOrWhiteSpace(name) && !IsValidName(name))
        {
            throw new ArgumentException($"名前は 1〜{MaxNameLength} 文字です", nameof(name));
        }
        SessionEnded? ended = null;
        lock (_gate)
        {
            if (_running is not null)
            {
                if (isAuto || !_running.Info.IsAuto)
                {
                    return false;
                }
                ended = StopCore(SessionEndReason.Manual, _clock.UtcNow);
            }
            var now = _clock.UtcNow;
            var info = new ActiveSession(Guid.NewGuid(), string.IsNullOrWhiteSpace(name) ? DefaultName(now, isAuto) : name, isAuto, now);
            _running = new Running(info);
            _active = info;
            WriteMark(info);
            _log.Information("セッションを始めました: {Name}", info.Name);
        }
        Raise(ended);
        return true;
    }

    /// <summary>終える。保存した記録を返す(記録中でない・5 分未満の自動なら null)。</summary>
    public SessionRecord? Stop(SessionEndReason reason)
    {
        SessionEnded? ended;
        lock (_gate)
        {
            if (_running is null)
            {
                return null;
            }
            ended = StopCore(reason, _clock.UtcNow);
        }
        Raise(ended);
        return ended.Saved;
    }

    /// <summary>取得スレッドから。開始から 12 時間(batch.UtcAt で判定)たっていたら、その取得は入れずに終える。</summary>
    /// <param name="fpsTarget">今の FPS の対象のプロセスの名前(測っていなければ null)。</param>
    public void OnSample(SampleBatch batch, ISensorDirectory directory, PowerLine power, bool alertHot, string? fpsTarget = null)
    {
        SessionEnded? ended = null;
        lock (_gate)
        {
            if (_running is not { } r)
            {
                return;
            }
            if (batch.UtcAt - r.Info.StartedAtUtc >= MaxDuration)
            {
                ended = StopCore(SessionEndReason.Timeout, r.Info.StartedAtUtc + MaxDuration);
            }
            else
            {
                r.Add(batch, directory, power, alertHot, fpsTarget);
            }
        }
        Raise(ended);
    }

    /// <summary>
    /// 名前を変える(記録中のセッションも、保存したセッションも)。名前が 1〜30 文字でなければ ArgumentException。
    /// 見つからなければ false。
    /// </summary>
    public bool Rename(Guid id, string name)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException($"名前は 1〜{MaxNameLength} 文字です", nameof(name));
        }
        lock (_gate)
        {
            if (_running is { } r && r.Info.Id == id)
            {
                r.Info = r.Info with { Name = name };
                _active = r.Info;
                WriteMark(r.Info);
                return true;
            }
            var i = _sessions.FindIndex(s => s.Id == id);
            if (i < 0)
            {
                return false;
            }
            _sessions[i] = _sessions[i] with { Name = name };
            SaveLocked();
            return true;
        }
    }

    public bool Delete(Guid id)
    {
        lock (_gate)
        {
            if (_sessions.RemoveAll(s => s.Id == id) == 0)
            {
                return false;
            }
            SaveLocked();
            return true;
        }
    }

    private SessionEnded StopCore(SessionEndReason reason, DateTime endedUtc)
    {
        var r = _running!;
        _running = null;
        _active = null;
        DeleteMark();
        SessionRecord? saved = null;
        if (r.Info.IsAuto && endedUtc - r.Info.StartedAtUtc < MinAutoDuration)
        {
            _log.Information("5 分未満の自動のセッションは保存しません: {Name}", r.Info.Name);
        }
        else
        {
            saved = r.ToRecord(reason, endedUtc);
            _sessions.Add(saved);
            var over = _sessions.Count - MaxSessions;
            if (over > 0)
            {
                _sessions.RemoveRange(0, over);
                _log.Information("sessions.json が {Max} 件を超えたので、古い {Count} 件を消しました", MaxSessions, over);
            }
            SaveLocked();
            _log.Information("セッションを終えました: {Name} ({Reason})", r.Info.Name, reason);
        }
        return new SessionEnded(r.Info, reason, saved);
    }

    private void SaveLocked()
    {
        _sessionsView = [.. _sessions];
        try
        {
            JsonFile.SaveAtomic(_paths.SessionsFile, _sessions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // メモリ上の一覧は残すので、次の保存でまとめて書かれる
            _log.Error(ex, "sessions.json を保存できませんでした");
        }
    }

    // ---- 記録中の印(自分で作るファイルなので、終わったら消す) ----

    private void WriteMark(ActiveSession info)
    {
        try
        {
            JsonFile.SaveAtomic(_paths.ActiveSessionFile, new SessionMark(info.Name, info.StartedAtUtc));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "記録中の印を書けませんでした");
        }
    }

    private void DeleteMark()
    {
        try
        {
            File.Delete(_paths.ActiveSessionFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "記録中の印を消せませんでした");
        }
    }

    /// <summary>起動の時: 印が残っていれば前回は記録中のまま終わった。applog に書いて印を消す。</summary>
    private SessionMark? ReadLeftoverMark()
    {
        var path = _paths.ActiveSessionFile;
        if (!File.Exists(path))
        {
            return null;
        }
        SessionMark? mark = null;
        try
        {
            mark = JsonSerializer.Deserialize<SessionMark>(File.ReadAllText(path), JsonFile.Options);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _log.Warning(ex, "記録中の印を読めませんでした");
        }
        if (mark is { Name: not null })
        {
            _log.Warning("{Text}", AbandonedText(mark));
        }
        else
        {
            mark = null;
            _log.Warning("前回、記録中のセッションが保存されずに終わりました(印の中身は読めませんでした)");
        }
        DeleteMark();
        return mark;
    }

    private void Raise(SessionEnded? ended)
    {
        if (ended is not null)
        {
            Ended?.Invoke(ended);
        }
    }

    private sealed class Acc
    {
        public double Min = double.MaxValue;
        public double Max = double.MinValue;
        public double Sum;
        public long Count;

        public void Add(double v)
        {
            Min = Math.Min(Min, v);
            Max = Math.Max(Max, v);
            Sum += v;
            Count++;
        }
    }

    private sealed class GpuAcc(string name)
    {
        public string Name { get; } = name;
        public readonly Acc Load = new();
        public DiagCount High = DiagCount.Zero;
        public DiagCount Low = DiagCount.Zero;
        public DiagCount Vram = DiagCount.Zero;
    }

    private sealed class Running(ActiveSession info)
    {
        public ActiveSession Info { get; set; } = info;
        private readonly Dictionary<string, Acc> _values = new(StringComparer.Ordinal);
        // 鍵は HardwareIdentifier。再スキャンで構成が変われば別の GPU として数える(E-45)。並びは最初に見た順
        private readonly Dictionary<string, GpuAcc> _gpus = new(StringComparer.Ordinal);
        private readonly List<string> _gpuOrder = [];
        private readonly Dictionary<string, int> _fpsTargets = new(StringComparer.OrdinalIgnoreCase);
        private DiagCounts _counts = DiagCounts.Empty;

        public void Add(SampleBatch batch, ISensorDirectory directory, PowerLine power, bool alertHot, string? fpsTarget)
        {
            if (fpsTarget is not null)
            {
                _fpsTargets[fpsTarget] = _fpsTargets.GetValueOrDefault(fpsTarget) + 1;
            }
            foreach (var role in Roles.All.Where(r => !r.IsList))
            {
                if (directory.Representative(role.Id) is { } key && batch.Values.GetValueOrDefault(key) is { } v)
                {
                    if (!_values.TryGetValue(role.Id, out var acc))
                    {
                        _values[role.Id] = acc = new Acc();
                    }
                    acc.Add(v);
                }
            }

            var c = batch.Values.GetValueOrDefault(MaxCoreLoadKey);
            var m = directory.Representative(RoleIds.MemoryLoad) is { } mk ? batch.Values.GetValueOrDefault(mk) : null;
            _counts = _counts with
            {
                Samples = _counts.Samples + 1,
                CpuAtLeast90 = _counts.CpuAtLeast90.Add(Test(c, x => x >= Diagnosis.CpuHighPct)),
                CpuBelow80 = _counts.CpuBelow80.Add(Test(c, x => x < Diagnosis.CpuLowPct)),
                MemoryAtLeast90 = _counts.MemoryAtLeast90.Add(Test(m, x => x >= Diagnosis.MemoryHighPct)),
                Hot = _counts.Hot.Add(alertHot),
                Battery = _counts.Battery.Add(power == PowerLine.Battery),
            };

            foreach (var g in GpuReadings.Read(directory, batch))
            {
                if (!_gpus.TryGetValue(g.HardwareIdentifier, out var acc))
                {
                    _gpus[g.HardwareIdentifier] = acc = new GpuAcc(g.Name);
                    _gpuOrder.Add(g.HardwareIdentifier);
                }
                if (g.LoadPct is { } load)
                {
                    acc.Load.Add(load);
                }
                acc.High = acc.High.Add(Test(g.LoadPct, x => x >= Diagnosis.GpuHighPct));
                acc.Low = acc.Low.Add(Test(g.LoadPct, x => x < Diagnosis.GpuLowPct));
                acc.Vram = acc.Vram.Add(Test(g.VramPct, x => x >= Diagnosis.VramHighPct));
            }
        }

        /// <summary>値なしは null(分母に入れない)。</summary>
        private static bool? Test(double? v, Func<double, bool> condition) => v is { } d ? condition(d) : null;

        public SessionRecord ToRecord(SessionEndReason reason, DateTime endedUtc)
        {
            // FR-86: 使用率の平均が最も高い GPU(同じなら先に見た方)
            string? chosen = null;
            foreach (var id in _gpuOrder)
            {
                var acc = _gpus[id];
                if (acc.Load.Count > 0 && (chosen is null || acc.Load.Sum / acc.Load.Count > _gpus[chosen].Load.Sum / _gpus[chosen].Load.Count))
                {
                    chosen = id;
                }
            }
            var counts = _counts;
            if (chosen is not null)
            {
                var g = _gpus[chosen];
                counts = counts with { GpuAtLeast95 = g.High, GpuBelow85 = g.Low, VramAtLeast90 = g.Vram };
            }
            var diagnosis = Diagnosis.Evaluate(counts);
            return new SessionRecord
            {
                Id = Info.Id,
                Name = Info.Name,
                IsAuto = Info.IsAuto,
                StartedAtUtc = Info.StartedAtUtc,
                EndedAtUtc = endedUtc,
                EndReason = reason,
                Values = _values.ToDictionary(kv => kv.Key, kv => new SessionValueStats(kv.Value.Min, kv.Value.Max, kv.Value.Sum / kv.Value.Count, kv.Value.Count), StringComparer.Ordinal),
                BatteryRatio = counts.Samples == 0 ? 0 : (double)counts.Battery.Hits / counts.Samples,
                Gpu = chosen is null ? null : new SessionGpu(chosen, _gpus[chosen].Name),
                DiagCounts = counts,
                Diagnosis = diagnosis.TooShort ? null : diagnosis.HitRules,
                FpsProcess = _fpsTargets.Count == 0 ? null : _fpsTargets.MaxBy(t => t.Value).Key,
            };
        }
    }
}
