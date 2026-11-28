// CSV のログの書き手(仕様書 9.6・FR-19〜23・FR-26・E-9〜E-11)。取得スレッドの OnSample でログ間隔ごとに1行を溜め、
// 10 秒ごとと Flush・Dispose でファイルに流す。ファイルの切り替え・保存期間の削除・書けない時の停止と再開もここで行う。
using System.Globalization;
using System.Text;
using RigSight.Core.Catalog;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using Serilog;

namespace RigSight.Core.Log;

public sealed class CsvLogWriter : IDisposable
{
    private static readonly UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(5);

    private readonly AppPaths _paths;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly object _gate = new();
    private readonly StringBuilder _pending = new();

    // Configure で写し取った設定(LogSettings は可変なので参照を持たない)
    private bool _configured;
    private bool _enabled;
    private int _intervalSeconds = 5;
    private int _retentionDays;
    private string _folder = "";
    private TimeSpan _maxAge;
    private List<LogColumn> _columns = [];   // 今のファイルの列(書き始めた見出しは変えない)
    private List<LogColumn> _wanted = [];    // 最後の Configure の列。次に始めるファイルはこれを使う

    private FileStream? _file;
    private string? _filePath;
    private long _fileBytes;
    private long _pendingBytes;
    private DateTime _lastFlushUtc;
    private DateTime? _nextRowUtc;
    private SampleBatch? _latest;
    private SampleBatch? _lastWritten;
    private DateTime? _lastLocalDate;
    private bool _cleanedAtStart;
    private bool _paused;
    private string? _stopReason;
    private DateTime _retryAtUtc;
    private bool _disposed;
    private LogState _state = new(LogStateKind.Disabled, null, null);

    public CsvLogWriter(AppPaths paths, IClock clock, ILogger log)
    {
        _paths = paths;
        _clock = clock;
        _log = log;
    }

    /// <summary>このサイズを超えたら次の行から新しいファイル(FR-21)。試験で小さくする。</summary>
    internal long MaxFileBytes { get; set; } = 100L * 1024 * 1024;

    public LogState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public event Action<LogState>? StateChanged;

    public bool Paused
    {
        get
        {
            lock (_gate)
            {
                return _paused;
            }
        }
        set
        {
            LogState? changed;
            lock (_gate)
            {
                _paused = value;
                if (value)
                {
                    FlushCore();
                }
                changed = UpdateState();
            }
            Raise(changed);
        }
    }

    /// <summary>設定と列を入れ替える。列(鍵の並び)・ログ間隔・フォルダが変われば、次の行から新しいファイル。</summary>
    public void Configure(LogSettings settings, ISensorDirectory directory, int samplingIntervalMs)
    {
        var columns = BuildColumns(settings, directory);
        var folder = _paths.LogFolder(settings.Folder);
        LogState? changed;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            var restart = _file is not null &&
                (_intervalSeconds != settings.IntervalSeconds
                 || !string.Equals(_folder, folder, StringComparison.OrdinalIgnoreCase)
                 || !_columns.Select(c => c.Key).SequenceEqual(columns.Select(c => c.Key)));
            if (restart)
            {
                CloseFile();
            }
            _wanted = columns; // 別名の変更だけなら今のファイルは続け、次のファイルから新しい見出し
            _configured = true;
            _enabled = settings.Enabled;
            _intervalSeconds = settings.IntervalSeconds > 0 ? settings.IntervalSeconds : 5;
            _retentionDays = settings.RetentionDays;
            _folder = folder;
            _maxAge = TimeSpan.FromMilliseconds(2.0 * Math.Max(1, samplingIntervalMs));
            if (!_enabled)
            {
                CloseFile();
            }
            changed = UpdateState();
        }
        Raise(changed);
    }

    /// <summary>取得スレッドから。最新の値を覚え、行の時刻なら1行を溜める。</summary>
    public void OnSample(SampleBatch batch)
    {
        LogState? changed;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _latest = batch;
            changed = TickCore();
        }
        Raise(changed);
    }

    /// <summary>flush・0:00 の切り替えと削除・再開の試み・行の書き込み。</summary>
    public void Tick()
    {
        LogState? changed;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            changed = TickCore();
        }
        Raise(changed);
    }

    public void Flush()
    {
        LogState? changed;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            FlushCore();
            changed = UpdateState();
        }
        Raise(changed);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            CloseFile();
            _disposed = true;
        }
    }

    private LogState? TickCore()
    {
        if (!_configured)
        {
            return null;
        }
        var now = _clock.UtcNow;

        // ローカルの 0:00: 新しいファイルと保存期間の削除
        var localDate = now.ToLocalTime().Date;
        if (_lastLocalDate is { } last && last != localDate)
        {
            CloseFile();
            DeleteOld(now);
        }
        _lastLocalDate = localDate;

        if (now < _lastFlushUtc)
        {
            _lastFlushUtc = now; // 時刻が戻った
        }
        if (_file is not null && now - _lastFlushUtc >= FlushEvery)
        {
            FlushCore();
        }

        if (_stopReason is not null && _enabled && !_paused && now >= _retryAtUtc)
        {
            TryResume(now);
        }

        if (_enabled && !_paused && _stopReason is null)
        {
            WriteRowIfDue(now);
        }
        return UpdateState();
    }

    private void WriteRowIfDue(DateTime now)
    {
        var interval = TimeSpan.FromSeconds(_intervalSeconds);
        if (_nextRowUtc is { } due && due - now > interval)
        {
            _nextRowUtc = now; // 時刻が戻った
        }
        if (_nextRowUtc is { } next && now < next)
        {
            return;
        }
        var batch = _latest;
        if (batch is null || ReferenceEquals(batch, _lastWritten))
        {
            return; // 新しい取得を待つ(同じ値を2行にしない)
        }
        var scheduled = _nextRowUtc ?? now;
        _nextRowUtc = scheduled + interval > now ? scheduled + interval : now + interval;

        if (_file is null)
        {
            _columns = _wanted;
        }
        if (now - batch.UtcAt > _maxAge || _columns.Count == 0)
        {
            return; // FR-19: 最新の取得が取得間隔の 2 倍より古い回は書かない
        }
        if (_file is null && !OpenNewFile(now))
        {
            return;
        }
        var sb = new StringBuilder(32 + _columns.Count * 8);
        var at = new DateTime(batch.UtcAt.Ticks - batch.UtcAt.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        sb.Append(at.ToString(CsvFormat.UtcFormat, CultureInfo.InvariantCulture)).Append(',')
          .Append(at.ToLocalTime().ToString(CsvFormat.LocalFormat, CultureInfo.InvariantCulture));
        foreach (var c in _columns)
        {
            sb.Append(',');
            CsvFormat.AppendValue(sb, c.Kind, batch.Values.TryGetValue(c.Key, out var v) ? v : null);
        }
        sb.Append("\r\n");
        _pending.Append(sb);
        _pendingBytes += sb.Length; // 行は ASCII だけ
        _lastWritten = batch;
        if (_fileBytes + _pendingBytes > MaxFileBytes)
        {
            CloseFile(); // 次の行から新しいファイル
        }
    }

    private bool OpenNewFile(DateTime now)
    {
        if (!_cleanedAtStart)
        {
            _cleanedAtStart = true;
            DeleteOld(now);
        }
        try
        {
            Directory.CreateDirectory(_folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Stop(now, "フォルダを作れません", ex);
            return false;
        }

        var startedUtc = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var stem = CsvFormat.FileStem(startedUtc.ToLocalTime());
                var csv = Path.Combine(_folder, stem + ".csv");
                if (File.Exists(csv) || File.Exists(Path.Combine(_folder, stem + ".meta.json")))
                {
                    if (attempt >= 60)
                    {
                        throw new IOException("同じ時刻のログのファイルが多すぎます");
                    }
                    startedUtc = startedUtc.AddSeconds(1); // 同じ秒に始めたファイルとぶつけない
                    continue;
                }
                var meta = new LogMeta(LogMeta.CurrentSchema, startedUtc, _intervalSeconds,
                    [.. _columns.Select(c => new LogMetaColumn(c.Header, c.Key.Identifier, c.Kind, c.Unit, c.Device))]);
                JsonFile.SaveAtomic(CsvFormat.MetaPathFor(csv), meta); // meta を先に置く(読み手が meta の無い CSV を見ない)
                FileStream fs;
                try
                {
                    fs = new FileStream(csv, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096);
                }
                catch (IOException) when (File.Exists(csv) && attempt < 60)
                {
                    startedUtc = startedUtc.AddSeconds(1);
                    continue;
                }
                var header = new StringBuilder("UTC,ローカル時刻");
                foreach (var c in _columns)
                {
                    header.Append(',').Append(CsvFormat.Quote(c.Header));
                }
                header.Append("\r\n");
                var bytes = Utf8Bom.GetPreamble().Concat(Utf8Bom.GetBytes(header.ToString())).ToArray();
                _file = fs;
                _filePath = csv;
                fs.Write(bytes);
                fs.Flush();
                _fileBytes = bytes.Length;
                _lastFlushUtc = now;
                _log.Information("ログを始めました: {File}", csv);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Stop(now, StopReason(ex), ex);
            return false;
        }
    }

    private void FlushCore()
    {
        if (_file is null)
        {
            return;
        }
        _lastFlushUtc = _clock.UtcNow;
        if (_pending.Length == 0)
        {
            return;
        }
        try
        {
            var bytes = Encoding.UTF8.GetBytes(_pending.ToString());
            _file.Write(bytes);
            _file.Flush();
            _fileBytes += bytes.Length;
            _pending.Clear();
            _pendingBytes = 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Stop(_clock.UtcNow, StopReason(ex), ex);
        }
    }

    private void CloseFile()
    {
        FlushCore();
        if (_file is not null)
        {
            try
            {
                _file.Dispose();
            }
            catch (IOException ex)
            {
                _log.Warning(ex, "ログのファイルを閉じられませんでした");
            }
        }
        _file = null;
        _filePath = null;
        _fileBytes = 0;
        _pending.Clear();
        _pendingBytes = 0;
    }

    private void Stop(DateTime now, string reason, Exception ex)
    {
        _log.Warning(ex, "ログを止めました({Reason})", reason);
        _stopReason = reason;
        _retryAtUtc = now + RetryEvery;
        var file = _file;
        _file = null;
        _filePath = null;
        _fileBytes = 0;
        _pending.Clear();
        _pendingBytes = 0;
        try
        {
            file?.Dispose();
        }
        catch (IOException)
        {
            // 書けない状態のファイルを閉じる時の失敗は、止めた理由と同じなので重ねて扱わない
        }
    }

    private void TryResume(DateTime now)
    {
        var reason = _stopReason;
        _stopReason = null;
        _columns = _wanted;
        if (_columns.Count == 0 || OpenNewFile(now))
        {
            _log.Information("ログを再開しました(止めた理由: {Reason})", reason);
        }
    }

    internal static string StopReason(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "アクセス拒否",
        IOException io when (io.HResult & 0xFFFF) is 0x70 or 0x27 => "容量不足",
        _ => FirstLine(ex.Message),
    };

    private static string FirstLine(string s)
    {
        var i = s.AsSpan().IndexOfAny('\r', '\n');
        return i < 0 ? s : s[..i];
    }

    /// <summary>FR-23: 9.6 の形の名前で、名前の時刻が保存期間より前のファイルだけを消す。消せない物は飛ばす(E-11)。</summary>
    private void DeleteOld(DateTime now)
    {
        if (_retentionDays <= 0 || !Directory.Exists(_folder))
        {
            return;
        }
        var limit = now - TimeSpan.FromDays(_retentionDays);
        var deleted = 0;
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(_folder).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "ログのフォルダを読めませんでした: {Folder}", _folder);
            return;
        }
        foreach (var path in files)
        {
            if (!CsvFormat.TryParseName(Path.GetFileName(path), out var startUtc, out _) || startUtc >= limit)
            {
                continue;
            }
            try
            {
                File.Delete(path);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warning(ex, "古いログを消せませんでした(次の機会に試します): {File}", Path.GetFileName(path));
            }
        }
        if (deleted > 0)
        {
            _log.Information("保存期間を過ぎたログを {Count} 個消しました", deleted);
        }
    }

    private LogState? UpdateState()
    {
        var next = !_enabled ? new LogState(LogStateKind.Disabled, null, null)
            : _stopReason is not null ? new LogState(LogStateKind.Stopped, _stopReason, null)
            : _paused ? new LogState(LogStateKind.Paused, null, _filePath)
            : new LogState(LogStateKind.Running, null, _filePath);
        if (next == _state)
        {
            return null;
        }
        _state = next;
        return next;
    }

    private void Raise(LogState? changed)
    {
        if (changed is not null)
        {
            StateChanged?.Invoke(changed);
        }
    }

    /// <summary>FR-20: ログの対象から列を作る。鍵の重複と一覧に無い鍵は捨てる。</summary>
    internal static List<LogColumn> BuildColumns(LogSettings settings, ISensorDirectory directory)
    {
        IEnumerable<SensorKey> keys = settings.Target switch
        {
            LogTarget.All => directory.Sensors.Select(s => s.Key),
            LogTarget.Selected => settings.Selected.Select(directory.Resolve).OfType<SensorKey>(),
            _ => directory.RepresentativeKeys,
        };
        var infos = new List<SensorInfo>();
        var seen = new HashSet<SensorKey>();
        foreach (var key in keys)
        {
            if (seen.Add(key) && directory.Find(key) is { } info)
            {
                infos.Add(info);
            }
        }
        var headers = CsvFormat.Dedupe(infos.Select(i => CsvFormat.Header(directory.DisplayName(i.Key), CsvFormat.Unit(i.Kind))));
        return [.. infos.Select((info, n) => new LogColumn(info.Key, headers[n], info.Kind, CsvFormat.Unit(info.Kind), info.Device))];
    }
}
