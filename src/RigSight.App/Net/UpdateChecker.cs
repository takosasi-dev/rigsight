// 新しい版の確認の進め役: 自動(設定がオンの時だけ。起動の 1 分後から、前回から 24 時間たったら)と「今すぐ確認」。
// 通信は別スレッドで1本だけ。結果・設定の書き換え・通知は UI スレッドへ渡して行う。失敗は applog に1行で、やり直さない。
// 新しい版を自動の確認で見つけたら、トレイで版ごとに1回だけ知らせる。開くのは決まった頭の https の URL だけ。
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using RigSight.App.Services;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using RigSight.Core.Update;
using Serilog;

namespace RigSight.App.Net;

public sealed class UpdateChecker : IDisposable
{
    public const string NotifyTitle = "RigSight 新しい版";
    public static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan TickPeriod = TimeSpan.FromHours(1);

    private readonly IReleaseFeed _feed;
    private readonly Version _current;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly Action<Action> _postToUi;
    private readonly Func<UpdateSettings> _settings;
    private readonly Func<bool> _save;
    private readonly INotifier _notifier;
    private readonly CancellationTokenSource _stop = new();
    private Timer? _timer;
    private bool _disposed;

    /// <param name="settings">毎回読む(設定は読み直しで実体が替わる)。</param>
    /// <param name="save">設定の保存(UI スレッドで呼ぶ)。</param>
    public UpdateChecker(IReleaseFeed feed, Version current, IClock clock, ILogger log, Action<Action> postToUi,
        Func<UpdateSettings> settings, Func<bool> save, INotifier notifier)
    {
        _feed = feed;
        _current = ReleaseCheck.Normalize(current);
        _clock = clock;
        _log = log;
        _postToUi = postToUi;
        _settings = settings;
        _save = save;
        _notifier = notifier;
    }

    /// <summary>今の版(3つの数)。</summary>
    public Version Current => _current;

    public ILogger Log => _log;

    /// <summary>設定「新しい版を 1 日 1 回確認する」。</summary>
    public bool CheckDaily => _settings().CheckDaily;

    /// <summary>切り替えて保存する(UI スレッド)。保存に失敗したら元に戻して false。</summary>
    public bool SetCheckDaily(bool on)
    {
        var s = _settings();
        var before = s.CheckDaily;
        s.CheckDaily = on;
        if (_save())
        {
            return true;
        }
        _settings().CheckDaily = before;
        return false;
    }

    /// <summary>この起動で最後に確かめた結果(まだなら null)。UI スレッドで読む。</summary>
    public ReleaseCheckResult? Last { get; private set; }

    /// <summary>確認の最中か。UI スレッドで読む。</summary>
    public bool Checking { get; private set; }

    /// <summary>Checking か Last が変わった(UI スレッド)。</summary>
    public event Action? Changed;

    /// <summary>自動の確認の見張りを始める(本番の Start からだけ呼ぶ)。</summary>
    public void StartSchedule()
    {
        if (_disposed || _timer is not null)
        {
            return;
        }
        _timer = new Timer(_ => _postToUi(OnTick), null, FirstDelay, TickPeriod);
    }

    private void OnTick()
    {
        if (!_disposed && ReleaseCheck.IsDue(_settings(), _clock.UtcNow))
        {
            Begin(automatic: true);
        }
    }

    /// <summary>「今すぐ確認」(UI スレッド)。設定がオフでも確かめる。確認の最中なら何もしない。</summary>
    public void CheckNow() => Begin(automatic: false);

    private void Begin(bool automatic)
    {
        if (_disposed || Checking)
        {
            return;
        }
        Checking = true;
        Changed?.Invoke();
        var cancel = _stop.Token;
        // UI を止めないよう、通信は別スレッドで
        _ = Task.Run(() => RunAsync(automatic, cancel));
    }

    /// <summary>1回確かめる。結果は UI スレッドへ渡す。撮影・試験は作り物の取得元でこれを直接呼ぶ。</summary>
    internal async Task RunAsync(bool automatic, CancellationToken cancel = default)
    {
        var result = ReleaseCheckResult.Failed;
        try
        {
            var json = await _feed.FetchReleasesJsonAsync(cancel).ConfigureAwait(false);
            result = ReleaseCheck.Evaluate(json, _current);
            if (result.Status == UpdateStatus.Unknown)
            {
                _log.Warning("新しい版を確認できませんでした(応答から版を読めませんでした)");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            _log.Warning("新しい版を確認できませんでした({Kind}: {Message})", ex.GetType().Name, FirstLine(ex.Message));
        }
        finally
        {
            // 思わぬ例外でも「確認中」のまま残さない(例外はそのまま上の受け口へ)
            var r = result;
            _postToUi(() => Finish(r, automatic));
        }
    }

    private void Finish(ReleaseCheckResult result, bool automatic)
    {
        Checking = false;
        if (_disposed)
        {
            return;
        }
        Last = result;
        var s = _settings();
        // 失敗の時も書く(やり直さず、次は 24 時間後か押した時)
        s.LastCheckedUtc = _clock.UtcNow;
        var notify = automatic && ReleaseCheck.ShouldNotify(result, s.NotifiedVersion);
        if (notify)
        {
            s.NotifiedVersion = result.LatestTag;
        }
        _save();
        if (notify)
        {
            var url = result.ReleaseUrl;
            _notifier.Notify(NotifyTitle, "新しい版があります: " + result.LatestTag, () => OpenReleasePage(url, _log));
        }
        Changed?.Invoke();
    }

    /// <summary>リリースのページを既定のブラウザーで開く(フォルダを開くのと同じく explorer.exe に渡す)。決まった頭の https の URL だけ。</summary>
    public static string? OpenReleasePage(string url, ILogger log)
    {
        var safe = ReleaseCheck.SafeUrl(url);
        try
        {
            using var process = Process.Start(new ProcessStartInfo { FileName = "explorer.exe", ArgumentList = { safe }, UseShellExecute = false });
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            log.Warning(ex, "リリースのページを開けませんでした");
            return FirstLine(ex.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _timer?.Dispose();
        _stop.Cancel();
        _stop.Dispose();
    }

    private static string FirstLine(string text)
    {
        var i = text.IndexOfAny(['\r', '\n']);
        return i < 0 ? text : text[..i];
    }
}
