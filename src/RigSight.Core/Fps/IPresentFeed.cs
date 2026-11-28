// Present(画面に1枚出した)の記録の取得元の契約。本物は ETW を読む(Sensors)。撮影と試験は作り物を渡す。
// ゲームのプロセスには触らない: 受け取るのはプロセスの番号と時刻だけ。名前は IProcessSource の一覧で引く。
namespace RigSight.Core.Fps;

/// <summary>どの層が出した記録か。同じ1枚が Runtime と Kernel の両方に出るので、数えるときに分ける。</summary>
public enum PresentRuntime { Dxgi, D3D9, Kernel }

/// <param name="TimeMs">取得元の単調な時計のミリ秒(差だけを使う)。</param>
public readonly record struct PresentEvent(int ProcessId, double TimeMs, PresentRuntime Runtime);

public enum PresentFeedState { Stopped, Running, Unavailable }

public interface IPresentFeed : IDisposable
{
    PresentFeedState State { get; }

    /// <summary>Unavailable のときの理由の1行目(管理者でない、など)。</summary>
    string? ErrorFirstLine { get; }

    /// <summary>記録を受け取り始める。始められなければ false を返し、State を Unavailable にする(例外を外に出さない)。</summary>
    bool Start();

    void Stop();

    /// <summary>前の呼び出しの後に届いた記録を into に足す。取得スレッドから呼ぶ。
    /// 呼ばれない間に溜まる数には上限を持ち、超えたら古い物から捨てる。</summary>
    void Drain(List<PresentEvent> into);
}
