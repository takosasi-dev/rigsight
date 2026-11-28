// アプリの部品(取得・リングバッファ・ログ・アラート・セッション・記録・設定)を1か所で組み立ててつなぐ。
// 取得スレッドで受けた値を各部品に配り、画面には最新の1回分だけを UI スレッドへ渡す。
// センサー源・時計・置き場所は外から受け取るので、本番(LHM)でも撮影や試験(作り物)でも同じ組み立てで動く。
using RigSight.Core.Alerts;
using RigSight.Core.Catalog;
using RigSight.Core.Fps;
using RigSight.Core.Infra;
using RigSight.Core.Log;
using RigSight.Core.Model;
using RigSight.Core.Records;
using RigSight.Core.Sampling;
using RigSight.Core.Sessions;
using RigSight.Core.Settings;
using RigSight.Core.Update;
using RigSight.Core.Watch;
using Serilog;

namespace RigSight.App.Services;

/// <summary>トレイの通知。トレイができる前に出した通知は溜めておき、できた時に流す。</summary>
public interface INotifier
{
    void Notify(string title, string body, Action? onClick = null);
}

/// <summary>外から受け取る物(本番と撮影・試験で差し替える)。</summary>
public sealed record AppEnvironment(
    AppPaths Paths,
    IClock Clock,
    ILogger Log,
    ISensorSource Source,
    IStaticInfoSource StaticSource,
    IProcessSource? Processes,
    Func<PowerSnapshot> ReadPower,
    Func<DateTime> LastInputUtc,
    /// <summary>UI スレッドで実行する。撮影・試験ではその場で実行する物を渡す。</summary>
    Action<Action> PostToUi,
    /// <summary>Present の記録の取得元(FPS)。null なら FPS の機能を出さない。</summary>
    IPresentFeed? Presents = null,
    /// <summary>公開中の版の一覧の取得元(新しい版の確認)。null なら確認の機能を出さない。</summary>
    IReleaseFeed? Releases = null,
    /// <summary>同じ LAN から見る画面で待ち受けるアドレス。null なら機能を出さない(撮影・試験は null)。</summary>
    System.Net.IPAddress? LanAddress = null);

public sealed class AppServices : IDisposable, INotifier
{
    private readonly AppEnvironment _env;
    private readonly Lock _pendingGate = new();
    private readonly List<(string Title, string Body, Action? OnClick)> _queuedNotices = [];
    private readonly Dictionary<string, double> _driveMaxTemp = [];
    private volatile SensorCatalog _catalog = new([], new Dictionary<string, string>(), new Dictionary<string, string>());
    private volatile ProcessUsageResult _processUsage = ProcessUsageResult.Empty;
    private volatile PowerSnapshot _power;
    private INotifier? _notifier;
    private SampleBatch? _pendingUi;
    private bool _uiScheduled;
    private IReadOnlyList<ProcessSample>? _lastProcesses;
    private DateTime _lastProcessesAt;
    private DateOnly? _storageRecordedOn;
    private int _samplesSinceStart;
    private string _catalogStamp = "";
    private bool _disposed;

    public AppServices(AppEnvironment env)
    {
        _env = env;
        Paths = env.Paths;
        Clock = env.Clock;
        Log = env.Log;
        _power = env.ReadPower();

        SettingsStore = new SettingsStore(Paths, Clock, Log);
        var loaded = SettingsStore.Load();
        Settings = loaded.Value;
        StartupWarnings = loaded.Warnings;
        SettingsWereBroken = loaded.BrokenRenamedTo is not null;

        Hub = new SampleHub(env.Source, Clock, Log, EffectiveIntervalMs);
        AttachFps();
        Ring = new RingBufferStore(EffectiveIntervalMs);
        LogWriter = new CsvLogWriter(Paths, Clock, Log);
        Alerts = new AlertEngine();
        Sessions = new SessionRecorder(Paths, Clock, Log);
        AutoSession = new AutoSessionWatcher(Sessions);
        IdleWatcher = new IdleLoadWatcher();
        Energy = new EnergyMeter(Paths, Clock, Log);
        Markers = new MarkerStore(Paths, Clock, Log);
        ConfigChanges = new ConfigChangeDetector(Paths, Clock, Log);
        StorageHistory = new StorageHistory(Paths, Clock, Log);
        AlertHistory = new AlertHistory(Paths, Clock, Log);
        QueueRecordNotices();

        Hub.SampleArrived += OnSampleArrived;
        Hub.SensorsChanged += OnSensorsChanged;
        Hub.HealthChanged += h => env.PostToUi(() => HealthChanged?.Invoke(h));
        LogWriter.StateChanged += s => env.PostToUi(() => LogStateChanged?.Invoke(s));
        Sessions.Ended += e => env.PostToUi(() => SessionChanged?.Invoke());
    }

    // ---- 部品 ----
    public AppPaths Paths { get; }
    public IClock Clock { get; }
    public ILogger Log { get; }
    public SettingsStore SettingsStore { get; }
    public AppSettings Settings { get; private set; }
    public SampleHub Hub { get; }
    public RingBufferStore Ring { get; }
    public CsvLogWriter LogWriter { get; }
    public AlertEngine Alerts { get; }
    public SessionRecorder Sessions { get; }
    public AutoSessionWatcher AutoSession { get; }
    public IdleLoadWatcher IdleWatcher { get; }
    public EnergyMeter Energy { get; }
    public MarkerStore Markers { get; }
    public ConfigChangeDetector ConfigChanges { get; }
    public StorageHistory StorageHistory { get; }
    /// <summary>アラートの発報の履歴(新しい物は AlertHistoryChanged で知らせる)。</summary>
    public AlertHistory AlertHistory { get; }

    /// <summary>今のセンサーの一覧(別名・代表センサーつき)。再スキャンや設定の変更で新しい実体に替わる。</summary>
    public SensorCatalog Catalog => _catalog;

    /// <summary>仕様(WMI)。読み終わるまでは StaticInfo.Empty。</summary>
    public StaticInfo Static { get; private set; } = StaticInfo.Empty;
    public bool StaticLoaded { get; private set; }
    public PawnIoState PawnIo { get; private set; } = new(true, null);

    public PowerSnapshot Power => _power;

    /// <summary>重いプロセスの一覧が使えるか(読み取りの口がある)。</summary>
    public bool ProcessesAvailable => _env.Processes is not null;
    public ProcessUsageResult ProcessUsage => _processUsage;

    /// <summary>読み込みのときに直した内容・壊れていた知らせ(起動後に通知する)。</summary>
    public IReadOnlyList<string> StartupWarnings { get; }
    public bool SettingsWereBroken { get; }

    /// <summary>直近の保存の失敗の理由(成功なら null)。</summary>
    public string? LastSaveError { get; private set; }

    /// <summary>今の取得間隔(バッテリーのときは、バッテリー用の間隔)。</summary>
    public int EffectiveIntervalMs =>
        _power is { HasBattery: true, Line: PowerLine.Battery } ? Settings.Power.BatteryIntervalMs : Settings.Sampling.IntervalMs;

    // ---- 知らせ(どれも UI スレッド)----
    /// <summary>新しい取得。溜まった分は捨てて最新の1回分だけが届く。</summary>
    public event Action<SampleBatch>? UiSample;
    /// <summary>センサーの一覧・別名・代表センサー・隠した行が変わった。</summary>
    public event Action? CatalogChanged;
    /// <summary>設定を保存して各部品に当てた後。</summary>
    public event Action? SettingsChanged;
    public event Action<SamplingHealth>? HealthChanged;
    public event Action<LogState>? LogStateChanged;
    public event Action<AlertFiring>? AlertFired;
    /// <summary>発報の履歴に足された・消された。</summary>
    public event Action? AlertHistoryChanged;
    /// <summary>セッションが始まった・終わった・消えた。</summary>
    public event Action? SessionChanged;
    public event Action? MarkersChanged;
    /// <summary>仕様(WMI)と PawnIO の状態を読み終えた・読み直した。</summary>
    public event Action? StaticChanged;
    public event Action? PowerChanged;

    // ---- 起動と終了 ----

    /// <summary>取得を始める。仕様(WMI)は裏で読む。</summary>
    public void Start()
    {
        ApplySettings(raise: false);
        Hub.Start();
        Task.Run(LoadStatic);
        StartUpdateChecks();
        Lan?.Apply();
    }

    /// <summary>撮影・試験用: スレッドを使わずに開き、仕様もその場で読む。値は PumpOnce で進める。</summary>
    public void StartSynchronously()
    {
        ApplySettings(raise: false);
        Hub.OpenNow();
        LoadStatic();
    }

    /// <summary>撮影・試験用: 1回分の取得を同期で行う。</summary>
    public void PumpOnce() => Hub.SampleOnce(1.0);

    private void LoadStatic()
    {
        try
        {
            var info = _env.StaticSource.Read();
            var pawn = _env.StaticSource.ReadPawnIo();
            var changes = ConfigChanges.Detect(info);
            _env.PostToUi(() =>
            {
                Static = info;
                PawnIo = pawn;
                StaticLoaded = true;
                StaticChanged?.Invoke();
                if (changes.Count > 0)
                {
                    var first = changes[0];
                    var more = changes.Count > 1 ? $" ほか {changes.Count - 1} 件" : "";
                    Notify("RigSight 構成の変化", $"{first.Item}: {first.Before} → {first.After}{more}");
                }
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException)
        {
            Log.Error(ex, "仕様の読み取りに失敗しました");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        StopUpdateChecks();
        _lan?.Dispose();
        Hub.Dispose();
        _env.Presents?.Dispose(); // FPS の ETW のセッションを必ず止める
        // 記録中のセッションは「アプリの終了」として残す(E-34)
        Sessions.Stop(SessionEndReason.AppExit);
        LogWriter.Dispose();
        Energy.Flush();
        _env.Source.Dispose();
    }

    // ---- 設定 ----

    /// <summary>設定を保存し、各部品に当てる。失敗したら false を返し、理由を LastSaveError に入れる(画面は値を元に戻す)。</summary>
    public bool Commit()
    {
        try
        {
            SettingsStore.Save(Settings);
            LastSaveError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error(ex, "設定を保存できませんでした");
            LastSaveError = FirstLine(ex.Message);
            return false;
        }
        ApplySettings(raise: true);
        return true;
    }

    /// <summary>保存に失敗した後などに、ファイルから読み直して画面の値を戻す。</summary>
    public void ReloadSettings()
    {
        Settings = SettingsStore.Load().Value;
        ApplySettings(raise: true);
    }

    private void ApplySettings(bool raise)
    {
        var interval = EffectiveIntervalMs;
        if (Hub.IntervalMs != interval)
        {
            Hub.SetInterval(interval);
            Ring.Reset(interval);
        }
        Energy.IntervalMs = interval;
        AutoSession.Configure(Settings.AutoSession);
        IdleWatcher.Configure(Settings.IdleAlert);
        Fps?.Configure(Settings.Fps);
        var catalogChanged = RebuildCatalog();
        if (raise)
        {
            SettingsChanged?.Invoke();
            if (catalogChanged)
            {
                CatalogChanged?.Invoke();
            }
        }
    }

    /// <summary>一覧を作り直し、一覧に依る部品(ログ・アラート)に当て直す。別名・代表・センサーが変わっていたら true。</summary>
    private bool RebuildCatalog()
    {
        var catalog = new SensorCatalog(Hub.Sensors, Settings.Aliases, Settings.Representatives);
        _catalog = catalog;
        LogWriter.Configure(Settings.Log, catalog, EffectiveIntervalMs);
        Alerts.Configure(Settings.Alerts, catalog);

        var stamp = string.Join('|',
            Hub.Sensors.Count,
            string.Join(',', Hub.Sensors.Select(s => s.Key.Identifier)).GetHashCode(StringComparison.Ordinal),
            string.Join(',', Settings.Aliases.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value)),
            string.Join(',', Settings.Representatives.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value)),
            string.Join(',', Settings.HiddenSensors));
        var changed = stamp != _catalogStamp;
        _catalogStamp = stamp;
        return changed;
    }

    /// <summary>別名を付ける・消す(null か空で LHM の名前に戻す)。不正な別名は付けずに false。</summary>
    public bool SetAlias(SensorKey key, string? alias)
    {
        if (string.IsNullOrWhiteSpace(alias))
        {
            Settings.Aliases.Remove(key.Identifier);
        }
        else if (Aliases.IsValid(alias))
        {
            Settings.Aliases[key.Identifier] = alias;
        }
        else
        {
            return false;
        }
        return Commit();
    }

    /// <summary>代表センサーを手で選ぶ(null で自動選択に戻す)。</summary>
    public bool SetRepresentative(string roleId, SensorKey? key)
    {
        if (key is { } k)
        {
            Settings.Representatives[roleId] = k.Identifier;
        }
        else
        {
            Settings.Representatives.Remove(roleId);
        }
        return Commit();
    }

    public void SetSensorHidden(SensorKey key, bool hidden)
    {
        Settings.HiddenSensors.Remove(key.Identifier);
        if (hidden)
        {
            Settings.HiddenSensors.Add(key.Identifier);
        }
        Commit();
    }

    public bool IsHidden(SensorKey key) => Settings.HiddenSensors.Contains(key.Identifier);

    // ---- 操作 ----

    public void Rescan()
    {
        Log.Information("再スキャンを頼みました");
        Hub.RequestRescan();
        Task.Run(LoadStatic);
    }

    /// <summary>スリープ・休止からの復帰。次の2回の取得結果を捨てる(FR-7)。</summary>
    public void NotifyResumed()
    {
        Log.Information("スリープ・休止から復帰しました");
        Hub.NotifyResumed();
    }

    /// <summary>電源の状態が変わった(呼び側が 5 秒の待ちを入れてから呼ぶ。E-36)。</summary>
    public void SetPower(PowerSnapshot power)
    {
        if (power == _power)
        {
            return;
        }
        _power = power;
        ApplySettings(raise: false);
        PowerChanged?.Invoke();
    }

    /// <summary>セッションを始める・終える(ダッシュボード・トレイ・ホットキーから)。</summary>
    public void ToggleSession()
    {
        if (Sessions.Active is not null)
        {
            Sessions.Stop(SessionEndReason.Manual);
        }
        else
        {
            Sessions.Start(null, isAuto: false);
        }
        SessionChanged?.Invoke();
    }

    /// <summary>名前を付けて手動のセッションを始める(null か空白なら既定の名前)。記録中なら何もしない。</summary>
    public void StartSession(string? name)
    {
        if (Sessions.Active is null || Sessions.Active.IsAuto)
        {
            Sessions.Start(name, isAuto: false);
            SessionChanged?.Invoke();
        }
    }

    /// <summary>セッションの名前を変える(記録中も可)。名前が正しくなければ false。</summary>
    public bool RenameSession(Guid id, string name)
    {
        if (!SessionRecorder.IsValidName(name) || !Sessions.Rename(id, name))
        {
            return false;
        }
        SessionChanged?.Invoke();
        return true;
    }

    public void ClearAlertHistory()
    {
        AlertHistory.Clear();
        AlertHistoryChanged?.Invoke();
    }

    public Marker AddMarker(string? label = null)
    {
        var marker = Markers.Add(Clock.UtcNow, MarkerStore.IsValidLabel(label) ? label! : MarkerStore.DefaultLabel);
        MarkersChanged?.Invoke();
        return marker;
    }

    public void RemoveMarker(Guid id)
    {
        if (Markers.Remove(id))
        {
            MarkersChanged?.Invoke();
        }
    }

    public void RenameMarker(Guid id, string label)
    {
        if (Markers.Rename(id, label))
        {
            MarkersChanged?.Invoke();
        }
    }

    /// <summary>最小・最大・平均を全センサーまとめて消す(FR-15)。</summary>
    public void ResetStats() => Ring.ResetStats();

    // ---- 値の読み取り(画面用)----

    /// <summary>値の参照(役割の ID かセンサーの鍵)の今の値。未割り当て・値なしは null。</summary>
    public double? Value(string valueRef, SampleBatch? batch = null)
    {
        batch ??= Hub.Latest;
        return batch is not null && _catalog.Resolve(valueRef) is { } key ? batch.Values.GetValueOrDefault(key) : null;
    }

    public double? Value(SensorKey key, SampleBatch? batch = null) => (batch ?? Hub.Latest)?.Values.GetValueOrDefault(key);

    // ---- 通知 ----

    /// <summary>トレイができたら呼ぶ。溜めていた通知を流す。</summary>
    public void AttachNotifier(INotifier notifier)
    {
        _notifier = notifier;
        foreach (var (title, body, onClick) in _queuedNotices)
        {
            notifier.Notify(title, body, onClick);
        }
        _queuedNotices.Clear();
    }

    public void Notify(string title, string body, Action? onClick = null)
    {
        if (_notifier is { } n)
        {
            n.Notify(title, body, onClick);
        }
        else if (_queuedNotices.Count < 8)
        {
            _queuedNotices.Add((title, body, onClick));
        }
    }

    /// <summary>
    /// 起動の時: 壊れて改名した記録のファイル(9.16)と、前回の異常終了で残ったセッション(E-34)を、トレイの通知で1回ずつ知らせる
    /// (トレイができるまでは溜めておく)。
    /// </summary>
    private void QueueRecordNotices()
    {
        var renamed = new List<string>();
        if (Sessions.BrokenRenamedTo is { } s)
        {
            renamed.Add(s);
        }
        renamed.AddRange(Markers.RenamedBrokenFiles);
        renamed.AddRange(Energy.RenamedBrokenFiles);
        renamed.AddRange(ConfigChanges.RenamedBrokenFiles);
        renamed.AddRange(StorageHistory.RenamedBrokenFiles);
        renamed.AddRange(AlertHistory.RenamedBrokenFiles);
        if (renamed.Count > 0)
        {
            var more = renamed.Count > 1 ? $" ほか {renamed.Count - 1} 件" : "";
            Notify("RigSight 記録", $"壊れていた記録のファイルを {Path.GetFileName(renamed[0])} に改名し、空から始めました{more}");
        }
        if (Sessions.Abandoned is { } mark)
        {
            Notify("RigSight セッション", SessionRecorder.AbandonedText(mark));
        }
    }

    // ---- 取得スレッド ----

    private void OnSensorsChanged()
    {
        Ring.KeepOnly(Hub.Sensors.Select(s => s.Key));
        // 一覧に依る部品は取得スレッドで当て直す(次の取得が古い一覧で評価されないように)
        RebuildCatalog();
        _env.PostToUi(() => CatalogChanged?.Invoke());
    }

    private void OnSampleArrived(SampleBatch batch)
    {
        var catalog = _catalog;
        Ring.Append(batch);
        LogWriter.OnSample(batch);

        var fired = Alerts.Evaluate(batch);
        var power = _power.Line;
        Sessions.OnSample(batch, catalog, power, Alerts.Hot, FpsTargetName);
        var wasActive = Sessions.Active?.Id;
        AutoSession.OnSample(batch, catalog);
        if (Sessions.Active?.Id != wasActive)
        {
            _env.PostToUi(() => SessionChanged?.Invoke());
        }
        Energy.OnSample(batch, catalog.Resolve(RoleIds.CpuPower), catalog.Resolve(RoleIds.GpuPower));
        UpdateProcesses(batch.UtcAt);
        TrackStorage(batch, catalog);

        if (Settings.IdleAlert.Enabled)
        {
            var names = _processUsage.TopCpu.Take(3).Select(p => p.Name).ToList();
            if (IdleWatcher.OnSample(batch, catalog, _env.LastInputUtc(), names.Count > 0 ? names : null) is { } notice)
            {
                _env.PostToUi(() => Notify(notice.Title, notice.Body));
            }
        }

        foreach (var f in fired)
        {
            Log.Information("アラートの発報: {Name} {Value}(通知 {Notify})", f.DisplayName, f.Value, f.Notify);
            AlertHistory.Add(f);
            _env.PostToUi(() => AlertFired?.Invoke(f));
        }
        if (fired.Count > 0)
        {
            _env.PostToUi(() => AlertHistoryChanged?.Invoke());
        }

        // 画面へは最新の1回分だけ。UI が遅れている間に来た分は上書きする
        lock (_pendingGate)
        {
            _pendingUi = batch;
            if (_uiScheduled)
            {
                return;
            }
            _uiScheduled = true;
        }
        _env.PostToUi(DeliverUi);
    }

    private void DeliverUi()
    {
        SampleBatch? batch;
        lock (_pendingGate)
        {
            batch = _pendingUi;
            _pendingUi = null;
            _uiScheduled = false;
        }
        if (batch is not null)
        {
            UiSample?.Invoke(batch);
        }
    }

    /// <summary>重いプロセスの一覧を 2 秒ごとに作る。カードも放置の通知も使っていないときは読まない。</summary>
    private void UpdateProcesses(DateTime utcNow)
    {
        if (_env.Processes is not { } source)
        {
            return;
        }
        var wanted = Settings.IdleAlert.Enabled || Settings.Dashboard.Cards.Any(c => c is { Kind: CardKind.Processes, Hidden: false });
        if (!wanted)
        {
            _lastProcesses = null;
            return;
        }
        var elapsed = (utcNow - _lastProcessesAt).TotalSeconds;
        if (_lastProcesses is not null && elapsed < 2)
        {
            return;
        }
        try
        {
            var current = source.Snapshot();
            if (_lastProcesses is { } previous && elapsed is > 0 and < 30)
            {
                _processUsage = Core.Watch.ProcessUsage.Compute(previous, current, elapsed, Environment.ProcessorCount);
            }
            _lastProcesses = current;
            _lastProcessesAt = utcNow;
        }
        catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException or OutOfMemoryException)
        {
            Log.Warning(ex, "プロセスの一覧を読めませんでした");
        }
    }

    /// <summary>ドライブごとのその日の最高温度を覚え、起動後とローカルの日付が変わった時に1日1件を記録する(FR-93)。</summary>
    private void TrackStorage(SampleBatch batch, SensorCatalog catalog)
    {
        var drives = catalog.Drives(batch.Values);
        foreach (var d in drives)
        {
            if (d.TemperatureC is { } t)
            {
                _driveMaxTemp[d.HardwareIdentifier] = Math.Max(t, _driveMaxTemp.GetValueOrDefault(d.HardwareIdentifier, double.MinValue));
            }
        }
        _samplesSinceStart++;
        var today = DateOnly.FromDateTime(batch.UtcAt.ToLocalTime());
        // 起動の直後は値がそろっていないことがあるので、少し待ってから記録する
        if (drives.Count == 0 || _samplesSinceStart < 5 || _storageRecordedOn == today)
        {
            return;
        }
        var dayChanged = _storageRecordedOn is not null;
        _storageRecordedOn = today;
        var readings = drives.Select(d => new StorageReading(
            d.HardwareIdentifier, d.Name,
            DriveValue(catalog, batch, d.HardwareIdentifier, "Data Written") is { } gb ? gb / 1024.0 : null,
            d.RemainingLifePct, d.PercentageUsedPct,
            _driveMaxTemp.TryGetValue(d.HardwareIdentifier, out var max) ? max : null)).ToList();
        StorageHistory.Record(readings);
        if (dayChanged)
        {
            _driveMaxTemp.Clear();
        }
    }

    private static double? DriveValue(SensorCatalog catalog, SampleBatch batch, string hardwareId, string name)
    {
        var sensor = catalog.Sensors.FirstOrDefault(s => s.HardwareIdentifier == hardwareId && s.LhmName == name && s.Kind == SensorKind.Data);
        return sensor is null ? null : batch.Values.GetValueOrDefault(sensor.Key);
    }

    // ---- FPS の計測----

    /// <summary>FPS の計測。取得元(Presents)かプロセスの一覧が無ければ null(FPS の機能を出さない)。</summary>
    public FpsMeter? Fps { get; private set; }

    /// <summary>今の FPS の対象のプロセスの名前。対象が無い・測っていなければ null。</summary>
    public string? FpsTargetName => Fps is { Enabled: true } f ? f.TargetName : null;

    private void AttachFps()
    {
        if (_env.Presents is { } presents && _env.Processes is { } processes)
        {
            Fps = new FpsMeter(presents, processes, Log);
            Hub.AttachFps(Fps);
        }
    }

    private static string FirstLine(string text)
    {
        var i = text.IndexOfAny(['\r', '\n']);
        return i < 0 ? text : text[..i];
    }

    // ---- 新しい版の確認----

    private Net.UpdateChecker? _updates;

    /// <summary>新しい版の確認。取得元(AppEnvironment.Releases)が無ければ null で、確認の UI を出さない。UI スレッドで読む。</summary>
    public Net.UpdateChecker? Updates => _updates ??= _env.Releases is { } feed ? CreateUpdateChecker(feed) : null;

    /// <summary>取得元を指定して作る(撮影は作り物の取得元を渡す)。</summary>
    internal Net.UpdateChecker CreateUpdateChecker(IReleaseFeed feed) =>
        new(feed, typeof(AppServices).Assembly.GetName().Version ?? new Version(0, 0, 0), Clock, Log, _env.PostToUi, () => Settings.Update, Commit, this);

    private void StartUpdateChecks() => Updates?.StartSchedule();

    private void StopUpdateChecks()
    {
        _updates?.Dispose();
        (_env.Releases as IDisposable)?.Dispose();
    }

    // ---- 同じ LAN から見る画面----

    private Net.LanService? _lan;

    /// <summary>同じ LAN から見る画面。待ち受けのアドレス(AppEnvironment.LanAddress)が無ければ null で、設定の分類を出さない。UI スレッドで読む。</summary>
    public Net.LanService? Lan => _lan ??= _env.LanAddress is { } address
        ? new(Net.LanService.ServerStart(address, RemoteJson, Log), Net.LanService.ReadLocalAddresses, () => Settings.Remote, Commit, Log)
        : null;

    /// <summary>待ち受けの関数とアドレスの一覧を指定して作る(撮影は待ち受けない作り物を渡す)。</summary>
    internal Net.LanService UseLan(Net.LanStart start, Func<IReadOnlyList<System.Net.IPAddress>> localAddresses)
    {
        _lan?.Dispose();
        return _lan = new(start, localAddresses, () => Settings.Remote, Commit, Log);
    }

    /// <summary>今の値の写し(JSON)。接続のスレッドから呼ばれる。</summary>
    internal string RemoteJson() => Core.Remote.RemoteSnapshot.ToJson(_catalog, Hub.Latest);
}
