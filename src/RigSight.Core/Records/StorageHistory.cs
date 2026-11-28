// ストレージの寿命の推移(FR-93・D-32・E-49・9.16 の storage-history.json、3650 日分)。ドライブごとに1日1件。
// 数値だけを受け取る(センサーの名前の解決は呼び側)。30 日・90 日の1日あたりの書き込み量を出し、残りの日数は予測しない。
using RigSight.Core.Infra;
using RigSight.Core.Model;
using Serilog;

namespace RigSight.Core.Records;

/// <summary>記録するときの入力。MaxTemperatureC は呼び側が知っているその日の最高温度。</summary>
public sealed record StorageReading(
    string HardwareIdentifier, string Model,
    double? DataWrittenTb, double? RemainingLifePct, double? PercentageUsedPct, double? MaxTemperatureC);

/// <summary>storage-history.json の1行。Date はローカルの日付。寿命は RemainingLifePct か PercentageUsedPct の片方。</summary>
public sealed record StorageHistoryEntry(
    DateOnly Date, string DriveKey,
    double? DataWrittenTb, double? RemainingLifePct, double? PercentageUsedPct, double? MaxTempC);

public sealed class StorageHistory
{
    public const int MaxDays = 3650;

    private readonly string _path;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly List<StorageHistoryEntry> _entries;
    // 取得スレッドが足し、画面のスレッドが読む
    private readonly Lock _gate = new();
    private readonly List<string> _renamed = [];

    public StorageHistory(AppPaths paths, IClock clock, ILogger log)
    {
        _path = paths.StorageHistoryFile;
        _clock = clock;
        _log = log;
        _entries = RecordFile.LoadList<StorageHistoryEntry>(_path, clock, log, _renamed, e => e.DriveKey is not null);
        _entries.Sort((a, b) => a.Date.CompareTo(b.Date));
    }

    public IReadOnlyList<string> RenamedBrokenFiles => _renamed;

    /// <summary>HardwareIdentifier と型番。同じ型番の2台は HardwareIdentifier で分かれる(E-49)。</summary>
    public static string DriveKey(string hardwareIdentifier, string model) => $"{hardwareIdentifier}|{model}";

    /// <summary>今日(ローカルの日付)の行を、まだ無いドライブの分だけ足す。足した行数を返す。</summary>
    public int Record(IEnumerable<StorageReading> drives)
    {
        lock (_gate)
        {
            return RecordLocked(drives);
        }
    }

    private int RecordLocked(IEnumerable<StorageReading> drives)
    {
        var today = LocalToday();
        var added = 0;
        foreach (var d in drives)
        {
            var key = DriveKey(d.HardwareIdentifier, d.Model);
            if (_entries.Any(e => e.Date == today && e.DriveKey == key))
            {
                continue;
            }
            // 9.4: Remaining Life が無いときだけ Percentage Used を持つ(100 から引いて直さない)
            _entries.Add(new StorageHistoryEntry(today, key, d.DataWrittenTb, d.RemainingLifePct,
                d.RemainingLifePct is null ? d.PercentageUsedPct : null, d.MaxTemperatureC));
            added++;
        }
        if (added > 0)
        {
            TrimOldDays();
            RecordFile.TrySave(_path, _entries, _log);
        }
        return added;
    }

    /// <summary>そのドライブの行を日付の古い順に。</summary>
    public IReadOnlyList<StorageHistoryEntry> Entries(string driveKey)
    {
        lock (_gate)
        {
            return [.. _entries.Where(e => e.DriveKey == driveKey)];
        }
    }

    /// <summary>
    /// 直近 days 日(今日を含めて今日 − days から)の1日あたりの書き込み量(TB/日)。
    /// 窓の中の最初と最後の記録の差 ÷ 日数。記録が2日分に満たない・値が減っているときは null。
    /// </summary>
    public double? WrittenTbPerDay(string driveKey, int days)
    {
        var from = LocalToday().AddDays(-days);
        List<StorageHistoryEntry> points;
        lock (_gate)
        {
            points = [.. _entries.Where(e => e.DriveKey == driveKey && e.Date >= from && e.DataWrittenTb is not null)];
        }
        if (points.Count < 2)
        {
            return null;
        }
        var first = points[0];
        var last = points[^1];
        var span = last.Date.DayNumber - first.Date.DayNumber;
        var written = last.DataWrittenTb!.Value - first.DataWrittenTb!.Value;
        return span > 0 && written >= 0 ? written / span : null;
    }

    private DateOnly LocalToday() => DateOnly.FromDateTime(_clock.UtcNow.ToLocalTime());

    private void TrimOldDays()
    {
        var dates = _entries.Select(e => e.Date).Distinct().Order().ToList();
        if (dates.Count <= MaxDays)
        {
            return;
        }
        var keepFrom = dates[^MaxDays];
        var removed = _entries.RemoveAll(e => e.Date < keepFrom);
        _log.Information("storage-history.json の上限 {Max} 日を超えたため古い {Removed} 行を消しました", MaxDays, removed);
    }
}
