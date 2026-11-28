// 履歴の読み込み(仕様書 9.6・FR-24・FR-25・FR-92・E-12・E-13・E-27・E-48)。範囲に重なる CSV を選び、meta の key で列を照合して読む。
// 線の切れ目は NaN の点で表す。散布図は同じ行に両方の値がある所だけを点にする。フォルダの中身は一切書き換えない。
using System.Globalization;
using System.Text;
using System.Text.Json;
using RigSight.Core.Infra;
using RigSight.Core.Model;

namespace RigSight.Core.Log;

public static class HistoryReader
{
    public static readonly TimeSpan MaxRange = TimeSpan.FromDays(7);
    public const int MaxScatterPoints = 20_000;

    private sealed record LogFile(string CsvPath, DateTime StartUtc, LogMeta? Meta);

    /// <summary>keys の値の履歴。範囲が 7 日を超えたら読まずに RangeTooLong。どのファイルにも無い鍵は結果に入れない。</summary>
    public static HistoryResult Read(string folder, DateTime fromUtc, DateTime toUtc, IReadOnlyList<SensorKey> keys,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        if (toUtc - fromUtc > MaxRange)
        {
            return new HistoryResult([], 0, [], RangeTooLong: true);
        }
        var builders = new SeriesBuilder?[keys.Count];
        var unreadable = new List<string>();
        var skipped = ReadRows(folder, fromUtc, toUtc, keys, unreadable, progress, ct,
            (columns, interval, time, values) =>
            {
                for (var i = 0; i < values.Length; i++)
                {
                    if (columns[i] is { } col)
                    {
                        (builders[i] ??= new SeriesBuilder(col)).Add(time, values[i], interval);
                    }
                }
            });
        var series = builders.OfType<SeriesBuilder>().Select(b => b.Build()).ToList();
        return new HistoryResult(series, skipped, unreadable, RangeTooLong: false);
    }

    /// <summary>散布図: X と Y の値が同じ行に両方ある所だけを点にし、20,000 点を超えたら等間隔に間引く。</summary>
    public static ScatterResult ReadScatter(string folder, DateTime fromUtc, DateTime toUtc, SensorKey x, SensorKey y,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        if (toUtc - fromUtc > MaxRange)
        {
            return new ScatterResult([], ScatterStatus.Ok, 0, [], RangeTooLong: true);
        }
        var points = new List<ScatterPoint>();
        var unreadable = new List<string>();
        // 記録されているかは meta の列で決める(行が無いだけなら NoCommonRows)
        var logged = ColumnsInRange(folder, fromUtc, toUtc).Select(c => c.Key).ToHashSet();
        var hasX = logged.Contains(x);
        var hasY = logged.Contains(y);
        var skipped = ReadRows(folder, fromUtc, toUtc, [x, y], unreadable, progress, ct,
            (_, _, time, values) =>
            {
                if (!double.IsNaN(values[0]) && !double.IsNaN(values[1]))
                {
                    points.Add(new ScatterPoint(time, values[0], values[1]));
                }
            });
        var status = !(hasX && hasY) ? ScatterStatus.NotLogged
            : points.Count == 0 ? ScatterStatus.NoCommonRows
            : ScatterStatus.Ok;
        return new ScatterResult(Thin(points, MaxScatterPoints), status, skipped, unreadable, RangeTooLong: false);
    }

    /// <summary>範囲に重なるログにある列の一覧(meta だけを読む)。同じ鍵は最初に出た物。</summary>
    public static IReadOnlyList<LogColumn> ColumnsInRange(string folder, DateTime fromUtc, DateTime toUtc)
    {
        var result = new List<LogColumn>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in FilesInRange(folder, fromUtc, toUtc))
        {
            foreach (var c in file.Meta?.Columns ?? [])
            {
                if (seen.Add(c.Key))
                {
                    result.Add(ToColumn(c));
                }
            }
        }
        return result;
    }

    internal static List<T> Thin<T>(List<T> points, int max)
    {
        if (points.Count <= max)
        {
            return points;
        }
        var result = new List<T>(max);
        for (var i = 0; i < max; i++)
        {
            result.Add(points[(int)((long)i * points.Count / max)]);
        }
        return result;
    }

    private static LogColumn ToColumn(LogMetaColumn c) => new(new SensorKey(c.Key), c.Header, c.Kind, c.Unit, c.Device);

    private delegate void RowHandler(LogColumn?[] columns, TimeSpan interval, DateTime timeUtc, double[] values);

    /// <summary>範囲の行を古いファイルから順に渡す。values は keys の順で、そのファイルに無い列と空欄は NaN。戻り値は飛ばした行の数。</summary>
    private static int ReadRows(string folder, DateTime fromUtc, DateTime toUtc, IReadOnlyList<SensorKey> keys,
        List<string> unreadable, IProgress<(int Done, int Total)>? progress, CancellationToken ct, RowHandler onRow)
    {
        var files = FilesInRange(folder, fromUtc, toUtc);
        var skipped = 0;
        var done = 0;
        progress?.Report((0, files.Count));
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (file.Meta is null)
            {
                unreadable.Add(Path.GetFileName(file.CsvPath));
            }
            else
            {
                try
                {
                    skipped += ReadFile(file.CsvPath, file.Meta, fromUtc, toUtc, keys, ct, onRow);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    unreadable.Add(Path.GetFileName(file.CsvPath));
                }
            }
            progress?.Report((++done, files.Count));
        }
        return skipped;
    }

    private static int ReadFile(string path, LogMeta meta, DateTime fromUtc, DateTime toUtc, IReadOnlyList<SensorKey> keys,
        CancellationToken ct, RowHandler onRow)
    {
        // keys[i] がこのファイルの何列目か(先頭の時刻2列を含めた位置)。無ければ -1
        var fieldOf = new int[keys.Count];
        var columns = new LogColumn?[keys.Count];
        for (var i = 0; i < keys.Count; i++)
        {
            fieldOf[i] = meta.Columns.FindIndex(c => c.Key == keys[i].Identifier);
            if (fieldOf[i] >= 0)
            {
                columns[i] = ToColumn(meta.Columns[fieldOf[i]]);
                fieldOf[i] += 2;
            }
        }
        if (columns.All(c => c is null))
        {
            return 0;
        }
        var expectedFields = meta.Columns.Count + 2;
        var interval = TimeSpan.FromSeconds(Math.Max(1, meta.LogIntervalSeconds));
        var wanted = new int[expectedFields]; // 列の位置 → keys の位置 + 1(0 は不要)
        for (var i = 0; i < keys.Count; i++)
        {
            if (fieldOf[i] >= 0)
            {
                wanted[fieldOf[i]] = i + 1;
            }
        }

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
        var length = fs.Length;
        var endsWithNewline = false;
        if (length > 0)
        {
            fs.Seek(length - 1, SeekOrigin.Begin);
            endsWithNewline = fs.ReadByte() == '\n';
            fs.Seek(0, SeekOrigin.Begin);
        }
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, 1 << 16);
        if (reader.ReadLine() is null)
        {
            return 0; // 見出しだけ・0 バイトは 0 行
        }
        var values = new double[keys.Count];
        var skipped = 0;
        var lineNo = 0;
        while (reader.ReadLine() is { } line)
        {
            if ((++lineNo & 0xFFF) == 0)
            {
                ct.ThrowIfCancellationRequested();
            }
            var isLast = reader.Peek() < 0;
            if (line.Length == 0 && isLast)
            {
                break;
            }
            if ((isLast && !endsWithNewline) || !TryParseRow(line, expectedFields, wanted, values, out var time))
            {
                skipped++; // E-13: 途中で切れた行
                continue;
            }
            if (time < fromUtc || time > toUtc)
            {
                continue;
            }
            onRow(columns, interval, time, values);
        }
        return skipped;
    }

    private static bool TryParseRow(string line, int expectedFields, int[] wanted, double[] values, out DateTime time)
    {
        time = default;
        var span = line.AsSpan();
        if (span.Count(',') + 1 != expectedFields)
        {
            return false;
        }
        Array.Fill(values, double.NaN);
        var field = 0;
        while (true)
        {
            var comma = span.IndexOf(',');
            var cell = comma < 0 ? span : span[..comma];
            if (field == 0)
            {
                if (!DateTime.TryParseExact(cell, CsvFormat.UtcFormat, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time))
                {
                    return false;
                }
            }
            else if (wanted[field] > 0 && cell.Length > 0 &&
                     double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            {
                values[wanted[field] - 1] = v;
            }
            if (comma < 0)
            {
                return true;
            }
            span = span[(comma + 1)..];
            field++;
        }
    }

    /// <summary>名前が 9.6 の形の CSV のうち、[開始, 次のファイルの開始か次の 0:00 の早いほう] が範囲に重なる物を古い順に。</summary>
    private static List<LogFile> FilesInRange(string folder, DateTime fromUtc, DateTime toUtc)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }
        var all = new List<LogFile>();
        foreach (var path in Directory.EnumerateFiles(folder, CsvFormat.Prefix + "*.csv"))
        {
            if (CsvFormat.TryParseName(Path.GetFileName(path), out var nameUtc, out var isCsv) && isCsv)
            {
                all.Add(new LogFile(path, nameUtc, null));
            }
        }
        all.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
        var result = new List<LogFile>();
        for (var i = 0; i < all.Count; i++)
        {
            // 書き手はローカルの 0:00 で必ず次のファイルにするので、行は始めた日の中に収まる
            var midnight = all[i].StartUtc.ToLocalTime().Date.AddDays(1).ToUniversalTime();
            var end = i + 1 < all.Count && all[i + 1].StartUtc < midnight ? all[i + 1].StartUtc : midnight;
            if (all[i].StartUtc > toUtc || end < fromUtc)
            {
                continue;
            }
            var meta = ReadMeta(CsvFormat.MetaPathFor(all[i].CsvPath));
            // meta の開始時刻のほうが正確(名前はローカルの秒まで)。範囲より後に始まったと分かれば外す
            if (meta is not null && meta.StartedAtUtc > toUtc)
            {
                continue;
            }
            result.Add(all[i] with { Meta = meta, StartUtc = meta?.StartedAtUtc ?? all[i].StartUtc });
        }
        result.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
        return result;
    }

    private static LogMeta? ReadMeta(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }
            var meta = JsonSerializer.Deserialize<LogMeta>(File.ReadAllText(path, Encoding.UTF8), JsonFile.Options);
            return meta is { SchemaVersion: LogMeta.CurrentSchema, Columns: not null } && meta.Columns.All(c => c?.Key is not null)
                ? meta
                : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>1つの値の点を溜め、時刻の差がログ間隔の 3 倍を超える所と時刻が戻った所に NaN を挟む(FR-25・E-27)。</summary>
    private sealed class SeriesBuilder(LogColumn column)
    {
        private readonly List<DateTime> _times = [];
        private readonly List<double> _values = [];
        private DateTime? _last;

        public void Add(DateTime time, double value, TimeSpan interval)
        {
            if (_last is { } last && (time - last > interval * 3 || time < last))
            {
                _times.Add(last);
                _values.Add(double.NaN);
            }
            _times.Add(time);
            _values.Add(value);
            _last = time;
        }

        public HistorySeries Build() => new(column, [.. _times], [.. _values]);
    }
}
