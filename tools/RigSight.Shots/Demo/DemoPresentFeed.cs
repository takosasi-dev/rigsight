// 撮影用の作り物の Present の取得元。本物の ETW は使わない。DemoClock の進みに合わせて、ゲーム(ExampleGame.exe)が
// ほぼ一定の間隔で出し、時々遅い1枚が混じる。ブラウザーと dwm.exe も少し出す(対象に選ばれない事が分かるように)。
using RigSight.Core.Fps;

namespace RigSight.Shots.Demo;

public sealed class DemoPresentFeed(DemoClock clock) : IPresentFeed
{
    private const int GamePid = 1200, BrowserPid = 2210, DwmPid = 9;
    private readonly DateTime _origin = clock.UtcNow;
    private readonly Random _random = new(27);
    private double _nextGame, _nextBrowser, _nextDwm;
    private int _frames;

    /// <summary>true で「管理者でない」の時と同じに、始められない。</summary>
    public bool Unavailable { get; init; }

    public PresentFeedState State { get; private set; }
    public string? ErrorFirstLine => Unavailable ? "管理者として起動していません" : null;

    public bool Start()
    {
        if (Unavailable)
        {
            State = PresentFeedState.Unavailable;
            return false;
        }
        State = PresentFeedState.Running;
        _nextGame = _nextBrowser = _nextDwm = (clock.UtcNow - _origin).TotalMilliseconds;
        return true;
    }

    public void Stop() => State = PresentFeedState.Stopped;

    public void Drain(List<PresentEvent> into)
    {
        if (State != PresentFeedState.Running)
        {
            return;
        }
        var now = (clock.UtcNow - _origin).TotalMilliseconds;
        // 7 分ごとに 40 秒ほど重い場面(60 fps 前後に落ちる)
        while (_nextGame < now)
        {
            into.Add(new PresentEvent(GamePid, _nextGame, PresentRuntime.Dxgi));
            into.Add(new PresentEvent(GamePid, _nextGame + 0.3, PresentRuntime.Kernel));
            var heavy = _nextGame % 420_000 > 300_000 && _nextGame % 420_000 < 340_000;
            var interval = (heavy ? 16.4 : 8.6) + _random.NextDouble() * 1.4;
            if (++_frames % 97 == 0)
            {
                interval = 24 + _random.NextDouble() * 10;
            }
            _nextGame += interval;
        }
        for (; _nextBrowser < now; _nextBrowser += 1000.0 / 30)
        {
            into.Add(new PresentEvent(BrowserPid, _nextBrowser, PresentRuntime.Dxgi));
        }
        for (; _nextDwm < now; _nextDwm += 1000.0 / 144)
        {
            into.Add(new PresentEvent(DwmPid, _nextDwm, PresentRuntime.Kernel));
        }
    }

    public void Dispose() => Stop();
}
