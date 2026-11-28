// 単一インスタンス(FR-38・E-22・INV-5): 名前付きの Mutex と、名前付きのイベント2つ(Show / ShowAck)だけでやりとりする。
// 1つ目は別スレッドで Show を待ち、UI スレッドでメイン画面を前に出してから ShowAck を立てる。
namespace RigSight.App.Host;

public sealed class SingleInstance : IDisposable
{
    public const string MutexName = @"Local\RigSight.SingleInstance";
    public const string ShowName = @"Local\RigSight.Show";
    public const string AckName = @"Local\RigSight.ShowAck";
    public static readonly TimeSpan AckTimeout = TimeSpan.FromSeconds(5);

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show = new(false, EventResetMode.AutoReset, ShowName);
    private readonly EventWaitHandle _ack = new(false, EventResetMode.AutoReset, AckName);
    private readonly ManualResetEvent _stop = new(false);
    private Thread? _listener;

    public SingleInstance()
    {
        _mutex = new Mutex(true, MutexName, out var createdNew);
        IsFirst = createdNew;
    }

    /// <summary>このプロセスが1つ目か。</summary>
    public bool IsFirst { get; }

    /// <summary>2つ目: 1つ目に合図し、返事を待つ。返事があれば true。</summary>
    public bool SignalFirst()
    {
        // 前に遅れて立った返事が残っていると、応答したと読み違えるので消してから合図する
        _ack.Reset();
        _show.Set();
        return _ack.WaitOne(AckTimeout);
    }

    /// <summary>1つ目: 合図を待ち始める。合図が来たら show を UI スレッドで呼び、終わったら返事を立てる。</summary>
    public void Listen(Action<Action> postToUi, Action show)
    {
        _listener = new Thread(() =>
        {
            while (WaitHandle.WaitAny([_show, _stop]) == 0)
            {
                postToUi(() =>
                {
                    show();
                    _ack.Set();
                });
            }
        })
        { IsBackground = true, Name = "RigSight.SingleInstance" };
        _listener.Start();
    }

    public void Dispose()
    {
        _stop.Set();
        _listener?.Join(TimeSpan.FromSeconds(1));
        _show.Dispose();
        _ack.Dispose();
        _stop.Dispose();
        _mutex.Dispose();
    }
}
