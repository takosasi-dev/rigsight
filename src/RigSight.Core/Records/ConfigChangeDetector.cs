// 構成の変化(FR-70・E-38)。StaticInfo の決まった項目を snapshot.json の前回の値と比べ、違えば config-changes.json(200 件)に足す。
// 初回(記録なし)は記録するだけ。今回取れなかった項目は変化にせず前回の値を残す。PC を特定できる値は扱わない。
using System.Globalization;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using Serilog;

namespace RigSight.Core.Records;

/// <summary>config-changes.json の1行。Item は画面に出す項目の名前。</summary>
public sealed record ConfigChange(DateTime AtUtc, string Item, string Before, string After);

public sealed class ConfigChangeDetector
{
    public const int MaxChanges = 200;

    private readonly string _snapshotPath;
    private readonly string _changesPath;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly List<string> _renamed = [];
    private readonly List<ConfigChange> _changes;
    private Dictionary<string, string>? _snapshot;

    public ConfigChangeDetector(AppPaths paths, IClock clock, ILogger log)
    {
        _snapshotPath = paths.SnapshotFile;
        _changesPath = paths.ConfigChangesFile;
        _clock = clock;
        _log = log;
        if (File.Exists(_snapshotPath))
        {
            var r = JsonFile.Load<Dictionary<string, string>?>(_snapshotPath, clock, () => null);
            RecordFile.Note(r, log, _renamed);
            _snapshot = r.Value?.Where(kv => kv.Value is not null).ToDictionary(StringComparer.Ordinal);
        }
        _changes = RecordFile.LoadList<ConfigChange>(_changesPath, clock, log, _renamed,
            c => c.Item is not null && c.Before is not null && c.After is not null);
    }

    public IReadOnlyList<string> RenamedBrokenFiles => _renamed;

    /// <summary>記録した変化の古い順の写し(「構成の変化」の一覧)。</summary>
    public IReadOnlyList<ConfigChange> History => [.. _changes];

    /// <summary>前回と比べて変わった項目を返し、記録する。初回は空を返す。</summary>
    public IReadOnlyList<ConfigChange> Detect(StaticInfo info)
    {
        var now = _clock.UtcNow;
        var firstTime = _snapshot is null;
        var snapshot = _snapshot ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var found = new List<ConfigChange>();
        foreach (var (item, value) in Items(info))
        {
            if (value is null)
            {
                continue; // E-38: 今回取れなかった項目は前回の値を残す
            }
            if (!firstTime && snapshot.TryGetValue(item, out var before) && before != value)
            {
                found.Add(new ConfigChange(now, item, before, value));
            }
            snapshot[item] = value;
        }
        _snapshot = snapshot;
        if (found.Count > 0)
        {
            foreach (var c in found)
            {
                _log.Information("構成の変化: {Item} {Before} → {After}", c.Item, c.Before, c.After);
            }
            _changes.AddRange(found);
            RecordFile.TrimOldest(_changes, MaxChanges, _changesPath, _log);
            RecordFile.TrySave(_changesPath, _changes, _log);
        }
        RecordFile.TrySave(_snapshotPath, snapshot, _log);
        return found;
    }

    /// <summary>FR-70 の項目と今回の値。取れなかった項目は null。</summary>
    internal static IReadOnlyList<(string Item, string? Value)> Items(StaticInfo i)
    {
        string? Section(string key, Func<string?> value) => i.Errors.ContainsKey(key) ? null : value();
        return
        [
            ("CPU の名前", Section("Cpu", () => Join(i.Cpus.Select(c => c.Name)))),
            ("GPU の名前", Section("Gpu", () => Join(i.Gpus.Select(g => g.Name)))),
            ("GPU のドライバの版", Section("Gpu", () => Join(i.Gpus.Select(g => Pair(g.Name, g.DriverVersion))))),
            ("マザーボードの型番", Section("Board", () => Blank(i.Board?.Product))),
            ("BIOS の版", Section("Bios", () => Blank(i.Bios?.Version))),
            ("メモリの枚数", Section("Memory", () => i.Memory.Count == 0 ? null : i.Memory.Count.ToString(CultureInfo.InvariantCulture))),
            ("メモリの合計の容量", Section("Memory", () => TotalGb(i.Memory))),
            ("ドライブの型番", Section("Disks", () => Join(i.Disks.Select(d => d.FriendlyName)))),
            ("ドライブのファームウェアの版", Section("Disks", () => Join(i.Disks.Select(d => Pair(d.FriendlyName, d.FirmwareVersion))))),
            ("OS のビルド", Section("Os", () => Blank(i.Os?.BuildNumber))),
        ];
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string? Pair(string? name, string? value) =>
        Blank(name) is { } n && Blank(value) is { } v ? $"{n}: {v}" : null;

    /// <summary>並びに左右されないよう並べ替えてつなぐ。空か、1つでも取れなければ null。</summary>
    private static string? Join(IEnumerable<string?> values)
    {
        var list = values.Select(Blank).ToList();
        if (list.Count == 0 || list.Any(v => v is null))
        {
            return null;
        }
        return string.Join(" / ", list.Order(StringComparer.Ordinal));
    }

    private static string? TotalGb(IReadOnlyList<MemoryModuleSpec> modules)
    {
        if (modules.Count == 0 || modules.Any(m => m.CapacityBytes is null))
        {
            return null;
        }
        var gb = modules.Sum(m => m.CapacityBytes!.Value) / (1024.0 * 1024 * 1024);
        return gb.ToString("0.#", CultureInfo.InvariantCulture) + " GB";
    }
}
