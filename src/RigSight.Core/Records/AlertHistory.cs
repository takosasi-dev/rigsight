// アラートの発報の履歴(alert-history.json、500 件まで)。発報のたびに1件を足して保存する(cooldown の内で通知しなかった発報も残す)。
// 取得スレッドから足し、画面のスレッドから読む・消すので錠で守る。壊れていたら 9.16 の形で改名して空から始める。
using RigSight.Core.Alerts;
using RigSight.Core.Format;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using Serilog;

namespace RigSight.Core.Records;

/// <param name="Sensor">センサーの鍵(詳細のページへ移るのに使う)。</param>
/// <param name="ValueText">単位つきの値(9.3 の桁。画面のほかの値と同じ「73.0 °C」の形)。</param>
/// <param name="ThresholdText">単位つきのしきい値。</param>
public sealed record AlertHistoryEntry(
    DateTime AtUtc, Guid RuleId, string Sensor, string DisplayName, double Value, string ValueText,
    Comparison Comparison, double Threshold, string ThresholdText, bool Notified);

public sealed class AlertHistory
{
    public const int MaxEntries = 500;

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly ILogger _log;
    private readonly List<AlertHistoryEntry> _items;
    private readonly List<string> _renamed = [];

    public AlertHistory(AppPaths paths, IClock clock, ILogger log)
    {
        _path = paths.AlertHistoryFile;
        _log = log;
        _items = RecordFile.LoadList<AlertHistoryEntry>(_path, clock, log, _renamed,
            e => e.Sensor is not null && e.DisplayName is not null && e.ValueText is not null && e.ThresholdText is not null);
        _items.Sort((a, b) => a.AtUtc.CompareTo(b.AtUtc));
        RecordFile.TrimOldest(_items, MaxEntries, _path, log);
    }

    /// <summary>読み込みで壊れていたため改名したファイル(通知に使う)。</summary>
    public IReadOnlyList<string> RenamedBrokenFiles => _renamed;

    /// <summary>時刻の古い順の写し。</summary>
    public IReadOnlyList<AlertHistoryEntry> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _items];
            }
        }
    }

    /// <summary>発報を1件足して保存する。上限を超えたら古い物から消す。</summary>
    public AlertHistoryEntry Add(AlertFiring f)
    {
        var kind = f.Kind ?? SensorKind.Other;
        var entry = new AlertHistoryEntry(f.AtUtc, f.RuleId, f.Key.Identifier, f.DisplayName, f.Value, ValueFormat.FormatWithUnit(kind, f.Value),
            f.Comparison, f.Threshold, ValueFormat.FormatWithUnit(kind, f.Threshold), f.Notify);
        lock (_gate)
        {
            var at = _items.FindLastIndex(e => e.AtUtc <= entry.AtUtc) + 1;
            _items.Insert(at, entry);
            RecordFile.TrimOldest(_items, MaxEntries, _path, _log);
            RecordFile.TrySave(_path, _items, _log);
        }
        return entry;
    }

    /// <summary>全部消す(ファイルは消さず、空の一覧を書く)。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
            RecordFile.TrySave(_path, _items, _log);
        }
        _log.Information("アラートの発報の履歴を消しました");
    }
}
