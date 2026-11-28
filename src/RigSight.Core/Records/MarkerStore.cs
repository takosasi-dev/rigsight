// 履歴の目印(FR-67・9.16 の markers.json、2000 件まで)。ホットキー(画面のスレッド)と履歴の画面から呼ばれるのでロックで守る。
// 変えるたびに一時ファイル経由で保存する。
using RigSight.Core.Infra;
using RigSight.Core.Model;
using Serilog;

namespace RigSight.Core.Records;

public sealed record Marker(Guid Id, DateTime AtUtc, string Label);

public sealed class MarkerStore
{
    public const int MaxMarkers = 2000;
    public const int MaxLabelLength = 30;
    /// <summary>ホットキーで付けたときのラベル(9.9)。</summary>
    public const string DefaultLabel = "目印";

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly ILogger _log;
    private readonly List<Marker> _items;
    private readonly List<string> _renamed = [];

    public MarkerStore(AppPaths paths, IClock clock, ILogger log)
    {
        _path = paths.MarkersFile;
        _log = log;
        _items = RecordFile.LoadList<Marker>(_path, clock, log, _renamed, m => m.Label is not null);
        _items.Sort((a, b) => a.AtUtc.CompareTo(b.AtUtc));
    }

    /// <summary>読み込みで壊れていたため改名したファイル(通知に使う)。</summary>
    public IReadOnlyList<string> RenamedBrokenFiles => _renamed;

    public static bool IsValidLabel(string? label) => label is { Length: >= 1 and <= MaxLabelLength } && !label.Any(char.IsControl);

    /// <summary>時刻の古い順の写し。</summary>
    public IReadOnlyList<Marker> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _items];
            }
        }
    }

    /// <summary>ラベルが 1〜30 文字でなければ ArgumentException。</summary>
    public Marker Add(DateTime atUtc, string label)
    {
        if (!IsValidLabel(label))
        {
            throw new ArgumentException($"目印のラベルは 1〜{MaxLabelLength} 文字です", nameof(label));
        }
        var marker = new Marker(Guid.NewGuid(), atUtc, label);
        lock (_gate)
        {
            var at = _items.FindLastIndex(m => m.AtUtc <= atUtc) + 1;
            _items.Insert(at, marker);
            RecordFile.TrimOldest(_items, MaxMarkers, _path, _log);
            RecordFile.TrySave(_path, _items, _log);
        }
        return marker;
    }

    public bool Rename(Guid id, string label)
    {
        if (!IsValidLabel(label))
        {
            throw new ArgumentException($"目印のラベルは 1〜{MaxLabelLength} 文字です", nameof(label));
        }
        lock (_gate)
        {
            var i = _items.FindIndex(m => m.Id == id);
            if (i < 0)
            {
                return false;
            }
            _items[i] = _items[i] with { Label = label };
            RecordFile.TrySave(_path, _items, _log);
            return true;
        }
    }

    public bool Remove(Guid id)
    {
        lock (_gate)
        {
            if (_items.RemoveAll(m => m.Id == id) == 0)
            {
                return false;
            }
            RecordFile.TrySave(_path, _items, _log);
            return true;
        }
    }
}
