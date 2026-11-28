// 起動から終了までの手順: applog・最上位の例外の受け口・管理者の確認(E-5)・単一インスタンス(FR-38)・部品の組み立て・
// トレイとホットキー・閉じたらトレイへ(FR-37)・電源と復帰(FR-7・FR-68・E-36)・終了の手順(トレイの終了・閉じる・サインアウト)。
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using RigSight.App.Native;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.App.Themes;
using RigSight.App.Tray;
using RigSight.App.Windows;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using RigSight.Sensors;
using RigSight.Sensors.Native;
using Serilog;
using Serilog.Core;

namespace RigSight.App.Host;

public sealed class AppHost
{
    public const string NotAdminMessage = "管理者として起動してください。RigSight はセンサーを読むために管理者の権限が要ります。";
    public const string NoResponseMessage = "すでに起動していますが応答がありません";
    private static readonly TimeSpan PowerSettle = TimeSpan.FromSeconds(5);

    private readonly Application _app;
    private readonly Dispatcher _dispatcher;
    private readonly Logger _log;
    private SingleInstance? _single;
    private AppServices? _services;
    private ShellController? _shell;
    private OverlayController? _overlay;
    private MiniController? _mini;
    private TrayHost? _tray;
    private DispatcherTimer? _powerTimer;
    private bool _exiting;

    public AppHost(Application app)
    {
        _app = app;
        _dispatcher = app.Dispatcher;
        var paths = AppPaths.Default();
        _log = new LoggerConfiguration()
            .WriteTo.File(Path.Combine(paths.AppLogFolder, "rigsight-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14, shared: true)
            .CreateLogger();
        Paths = paths;
        AutoStart = new AutoStartTask(_log);
    }

    /// <summary>今動いている AppHost(設定の画面がホットキーと自動起動の状態を読む)。</summary>
    public static AppHost? Current { get; private set; }

    public AppPaths Paths { get; }

    /// <summary>ホットキー(登録の失敗は Failures)。起動の途中までは null。</summary>
    public HotkeyService? Hotkeys { get; private set; }

    /// <summary>自動起動のタスク。状態は Refresh で読み直す。</summary>
    public AutoStartTask AutoStart { get; }

    /// <summary>起動の手順。false を返したら(管理者でない・すでに起動している)、そのまま終了する。</summary>
    public bool Start(string[] args)
    {
        Current = this;
        HookUnhandled();
        var trayOnly = args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        _log.Information("起動しました(版 {Version}、--tray {Tray})", typeof(AppHost).Assembly.GetName().Version, trayOnly);

        // 案内のダイアログもスキンの見た目で出せるよう、既定のスキンを先に当てる(設定を読む前)
        var defaults = new AppSettings();
        SkinManager.Apply(defaults.Skin, defaults.Mode);

        if (!IsAdministrator())
        {
            _log.Warning("管理者でないため終了します");
            Dialogs.Message(null, NotAdminMessage);
            EndEarly();
            return false;
        }

        _single = new SingleInstance();
        if (!_single.IsFirst)
        {
            var answered = _single.SignalFirst();
            _log.Information("すでに起動しているため終了します(1つ目の返事 {Answered})", answered);
            if (!answered)
            {
                Dialogs.Message(null, NoResponseMessage);
            }
            EndEarly();
            return false;
        }

        var clock = new SystemClock();
        var env = new AppEnvironment(Paths, clock, _log, new LhmSensorSource(_log), new StaticInfoReader(_log), new SystemProcesses(),
            PowerStatusReader.Read, () => InputNative.LastInputUtc(clock.UtcNow), a => _dispatcher.BeginInvoke(a),
            Presents: new Sensors.Fps.EtwPresentFeed(_log),
            Releases: new Net.GitHubReleaseFeed(typeof(AppHost).Assembly.GetName().Version ?? new Version(0, 0, 0)),
            LanAddress: System.Net.IPAddress.Any);
        var services = _services = new AppServices(env);
        var shell = _shell = new ShellController(services);
        var overlay = _overlay = new OverlayController(services);
        var mini = _mini = new MiniController(services);
        mini.SettingsRequested += () => shell.ShowMain(PageId.Settings, SettingsSection.Mini);

        _tray = new TrayHost(services, shell, overlay, mini, Exit);
        services.AttachNotifier(_tray);
        var hotkeys = Hotkeys = new HotkeyService(services, overlay, mini);
        // 設定のページが、自動起動のタスクとホットキーの登録の成否を読めるようにつなぐ
        Pages.SettingsPage.AutoStart = AutoStart;
        Pages.SettingsPage.HotkeyFailures = () => hotkeys.Failures;
        Pages.SettingsPage.HotkeyCapturing = hotkeys.SetSuspended;
        Pages.Settings.AboutView.Updates = services.Updates;
        Task.Run(AutoStart.Refresh);
        services.Start();
        NotifyStartupWarnings(services);

        shell.Window.CloseRequested = OnCloseRequested;
        _app.SessionEnding += OnSessionEnding;
        _powerTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = PowerSettle };
        _powerTimer.Tick += OnPowerSettled;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _single.Listen(a => _dispatcher.BeginInvoke(a), () => shell.ShowMain());

        if (!trayOnly)
        {
            shell.ShowMain();
        }
        return true;
    }

    // ---- 最上位の例外の受け口 ----

    private void HookUnhandled()
    {
        _app.DispatcherUnhandledException += (_, e) =>
        {
            // ファイルの sink は1件ごとに書き出すので、ここで閉じなくても残る
            _log.Fatal(e.Exception, "UI スレッドで捕まえていない例外が起きました");
            // 落ちた後にトレイに幽霊のアイコンが残らないよう、アイコンだけは消す
            _tray?.Dispose();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            _log.Fatal(e.ExceptionObject as Exception, "捕まえていない例外が起きました(終了する {Terminating}): {Object}", e.IsTerminating, e.ExceptionObject);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => _log.Error(e.Exception, "待たれていないタスクで例外が起きました");
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>設定の読み込みで直した内容・壊れていた知らせを1回だけ通知する(FR-47)。</summary>
    private static void NotifyStartupWarnings(AppServices services)
    {
        var warnings = services.StartupWarnings;
        if (warnings.Count > 0)
        {
            var more = warnings.Count > 1 ? $" ほか {warnings.Count - 1} 件" : "";
            services.Notify("RigSight 設定", warnings[0] + more);
        }
    }

    // ---- 閉じたらトレイへ ----

    private bool OnCloseRequested()
    {
        if (_exiting || _services is not { } services || _shell is not { } shell)
        {
            return false;
        }
        // 隠す前・終了の前に位置を覚える(閉じた後は RestoreBounds が空になる)
        shell.SavePlacement();
        if (!services.Settings.CloseToTray)
        {
            // 閉じている最中に Shutdown を呼ぶと窓を閉じ直すことになるので、隠してから後で終了の手順を通す
            _dispatcher.BeginInvoke(Exit);
            return true;
        }
        if (!services.Settings.Flags.TrayHintShown)
        {
            services.Settings.Flags.TrayHintShown = true;
            services.Commit();
            services.Notify("RigSight", "トレイで動いています");
        }
        return true;
    }

    // ---- 電源と復帰 ----

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        // SystemEvents は自分のスレッドで知らせることがあるので、UI スレッドに渡す
        var mode = e.Mode;
        _dispatcher.BeginInvoke(() =>
        {
            if (_exiting)
            {
                return;
            }
            if (mode == PowerModes.Resume)
            {
                _services?.NotifyResumed();
            }
            else if (mode == PowerModes.StatusChange)
            {
                // E-36: 最後の変化から 5 秒たってから1回だけ当てる
                _powerTimer?.Stop();
                _powerTimer?.Start();
            }
        });
    }

    private void OnPowerSettled(object? sender, EventArgs e)
    {
        _powerTimer?.Stop();
        if (!_exiting && _services is { } services)
        {
            var power = PowerStatusReader.Read();
            _log.Information("電源の状態: {Line}(バッテリー {HasBattery})", power.Line, power.HasBattery);
            services.SetPower(power);
        }
    }

    // ---- 終了 ----

    /// <summary>トレイの「終了」と、閉じたらトレイへがオフの閉じる。</summary>
    public void Exit()
    {
        if (Shutdown("終了の操作"))
        {
            Quit();
        }
    }

    /// <summary>Windows のサインアウト・シャットダウン。WPF がこの後で Shutdown するので、ここでは片付けだけ。</summary>
    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e) => Shutdown("セッションの終了(" + e.ReasonSessionEnding + ")");

    /// <summary>片付けの手順(1回だけ)。初めて通ったら true。</summary>
    private bool Shutdown(string reason)
    {
        if (_exiting)
        {
            return false;
        }
        _exiting = true;
        _log.Information("終了の手順を始めます: {Reason}", reason);
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _app.SessionEnding -= OnSessionEnding;
        _powerTimer?.Stop();
        _shell?.SavePlacement();
        _mini?.Close();
        _overlay?.Close();
        Hotkeys?.Dispose();
        _tray?.Dispose();
        _services?.Dispose();
        _single?.Dispose();
        _log.Information("終了しました");
        _log.Dispose();
        return true;
    }

    /// <summary>メッセージのループを始める前に終わる(管理者でない・2つ目の起動)。</summary>
    private void EndEarly()
    {
        _exiting = true;
        _single?.Dispose();
        _log.Information("終了しました");
        _log.Dispose();
    }

    private void Quit() => _app.Shutdown();
}
