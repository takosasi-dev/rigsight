// IPresentFeed の本物: ETW のリアルタイムのセッション(名前は固定 RigSight-Fps。ファイルには書かない)で Present の記録を受ける。
// 受け取るのはイベントのヘッダーのプロセスの番号と時刻だけ。ゲームのプロセスには触らず、名前も引かない。
// 作れない時(管理者でない等)は例外を外へ出さず Start が false。作るのは AppHost と Probe の fps だけ。
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using RigSight.Core.Fps;
using Serilog;

namespace RigSight.Sensors.Fps;

public sealed class EtwPresentFeed : IPresentFeed
{
    public const string SessionName = "RigSight-Fps";
    public const string NotElevatedMessage = "管理者として起動していません";
    /// <summary>Drain されない間に溜める上限(超えたら古い物から捨てる)。</summary>
    public const int MaxQueued = 200_000;

    // PresentMon の PresentData/ETW/*.h の値
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid DxgKrnl = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    private const int DxgiPresentStart = 42;
    private const int D3D9PresentStart = 1;
    private const int KernelPresentInfo = 184;
    private const ulong KernelPresentKeyword = 0x8000000;

    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly Queue<PresentEvent> _queue = new();
    private TraceEventSession? _session;
    private Thread? _thread;
    private volatile bool _stopping;
    private volatile PresentFeedState _state;
    private volatile string? _error;
    private long _ignored;

    public EtwPresentFeed(ILogger log) => _log = log;

    public PresentFeedState State => _state;

    public string? ErrorFirstLine => _error;

    /// <summary>受けたが Present でなかった記録の数(ID の絞り込みが効いているかを Probe で見るため)。</summary>
    public long Ignored => Interlocked.Read(ref _ignored);

    public bool Start()
    {
        if (_state == PresentFeedState.Running)
        {
            return true;
        }
        if (_session is not null)
        {
            Stop(); // 受け取りが外から止められた後の残り
        }
        if (TraceEventSession.IsElevated() != true)
        {
            return Fail(NotElevatedMessage, null);
        }
        TraceEventSession? session = null;
        try
        {
            StopLeftover();
            // Create は同じ名前の残りを止めて作り直す。ファイル名を渡さないのでリアルタイムだけ(.etl を書かない)
            session = new TraceEventSession(SessionName, TraceEventSessionOptions.Create) { StopOnDispose = true };
            session.Source.AllEvents += OnEvent;
            Enable(session, Dxgi, ulong.MaxValue, DxgiPresentStart);
            Enable(session, D3D9, ulong.MaxValue, D3D9PresentStart);
            Enable(session, DxgKrnl, KernelPresentKeyword, KernelPresentInfo);
            _stopping = false;
            _session = session;
            var source = session.Source;
            _thread = new Thread(() => Pump(source)) { IsBackground = true, Name = "RigSight.Fps" };
            _thread.Start();
            _error = null;
            _state = PresentFeedState.Running;
            _log.Information("FPS の計測を始めました(ETW のセッション {Name})", SessionName);
            return true;
        }
#pragma warning disable CA1031 // 取得元の境目。何が来ても外へ出さず「測れません」にする(契約)。applog に書く
        catch (Exception ex)
#pragma warning restore CA1031
        {
            session?.Dispose();
            _session = null;
            return Fail(FirstLine(ex.Message), ex);
        }
    }

    public void Stop()
    {
        var session = _session;
        _session = null;
        if (session is not null)
        {
            _stopping = true;
            try
            {
                session.Dispose(); // StopOnDispose: セッションを止める
            }
#pragma warning disable CA1031 // 止める時の失敗で終了の手順を止めない(applog に書く)
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _log.Warning(ex, "FPS の ETW のセッションを止められませんでした");
            }
            if (_thread is { } t && t != Thread.CurrentThread && !t.Join(TimeSpan.FromSeconds(3)))
            {
                _log.Warning("FPS の受け取りのスレッドが 3 秒で止まりませんでした");
            }
            _thread = null;
            _log.Information("FPS の計測を止めました");
        }
        lock (_gate)
        {
            _queue.Clear();
        }
        if (_state == PresentFeedState.Running)
        {
            _state = PresentFeedState.Stopped;
        }
    }

    public void Drain(List<PresentEvent> into)
    {
        lock (_gate)
        {
            into.AddRange(_queue);
            _queue.Clear();
        }
    }

    public void Dispose() => Stop();

    private static void Enable(TraceEventSession session, Guid provider, ulong keywords, int eventId) =>
        session.EnableProvider(provider, TraceEventLevel.Verbose, keywords, new TraceEventProviderOptions { EventIDsToEnable = [eventId] });

    /// <summary>強制終了などで残った同じ名前のセッションを止める。</summary>
    private void StopLeftover()
    {
        if (!TraceEventSession.GetActiveSessionNames().Contains(SessionName))
        {
            return;
        }
        using var old = TraceEventSession.GetActiveSession(SessionName);
        if (old is not null)
        {
            old.Stop();
            _log.Information("前回の FPS の ETW のセッションが残っていたので止めました");
        }
    }

    private void Pump(ETWTraceEventSource source)
    {
        try
        {
            source.Process();
        }
#pragma warning disable CA1031 // 受け取りのスレッドの最上位。プロセスを落とさず「測れません」にする(applog に書く)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (!_stopping)
            {
                Fail(FirstLine(ex.Message), ex);
            }
            return;
        }
        if (!_stopping)
        {
            Fail("FPS の ETW のセッションが外から止められました", null);
        }
    }

    private void OnEvent(TraceEvent data)
    {
        var id = (int)data.ID;
        var provider = data.ProviderGuid;
        PresentRuntime runtime;
        if (id == DxgiPresentStart && provider == Dxgi)
        {
            runtime = PresentRuntime.Dxgi;
        }
        else if (id == D3D9PresentStart && provider == D3D9)
        {
            runtime = PresentRuntime.D3D9;
        }
        else if (id == KernelPresentInfo && provider == DxgKrnl)
        {
            runtime = PresentRuntime.Kernel;
        }
        else
        {
            Interlocked.Increment(ref _ignored);
            return;
        }
        var e = new PresentEvent(data.ProcessID, data.TimeStampRelativeMSec, runtime);
        lock (_gate)
        {
            _queue.Enqueue(e);
            if (_queue.Count > MaxQueued)
            {
                _queue.Dequeue();
            }
        }
    }

    private bool Fail(string reason, Exception? ex)
    {
        _error = reason;
        _state = PresentFeedState.Unavailable;
        if (ex is null)
        {
            _log.Warning("FPS を測れません: {Reason}", reason);
        }
        else
        {
            _log.Warning(ex, "FPS を測れません: {Reason}", reason);
        }
        return false;
    }

    private static string FirstLine(string text)
    {
        var i = text.IndexOfAny(['\r', '\n']);
        return i < 0 ? text : text[..i];
    }
}
