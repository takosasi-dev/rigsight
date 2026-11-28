// 撮影用に、作り物のセンサー源で AppServices を組み立てる。データは一時フォルダに置き、スレッドは使わない。
// 作ったあとに値を進めておくので、グラフ・履歴・セッション・目印に中身がある状態で撮れる。
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.Core.Catalog;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Sessions;
using RigSight.Core.Settings;
using Serilog.Core;

namespace RigSight.Shots.Demo;

public sealed class DemoClock : IClock
{
    public DateTime UtcNow { get; set; }
}

public sealed class DemoHost
{
    /// <summary>筋書きの始まり(ローカルの 2026-10-27 20:30:00)。</summary>
    public static readonly DateTime Origin = new DateTime(2026, 10, 27, 20, 30, 0, DateTimeKind.Local).ToUniversalTime();

    private static readonly List<(AppServices Services, string Root)> Created = [];

    /// <summary>作り物でない環境(実機のセンサー)も、後片付けの対象に入れる。</summary>
    public static void Register(AppServices services, string root) => Created.Add((services, root));

    /// <summary>作った環境を閉じて、置いたファイルを消す(撮影の最後に呼ぶ)。</summary>
    public static void CleanupAll()
    {
        foreach (var (services, root) in Created)
        {
            services.Dispose();
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // 消せなくても撮影は済んでいる
            }
        }
        Created.Clear();
    }

    private DemoHost(AppServices services, DemoClock clock)
    {
        Services = services;
        Clock = clock;
    }

    /// <summary>いちばん最近に作った環境(動く画像を撮るときに、値を進めるために使う)。</summary>
    public static DemoHost? Last { get; private set; }

    /// <summary>Shell で開いたページ。</summary>
    public IPage? Page { get; private set; }

    public AppServices Services { get; }
    public DemoClock Clock { get; }

    /// <summary>
    /// 作り物の環境を作る。seconds 秒ぶん(既定 10 分)の値を 1 秒おきに進める。
    /// </summary>
    /// <param name="configure">値を進める前に設定を変える(保存はこちらで行う)。</param>
    /// <param name="withMotherboard">false でノート PC のように、マザーボードのセンサーを 0 個にする。</param>
    /// <param name="pawnIo">false で「PawnIO が入っていない」の帯が出る。</param>
    /// <param name="fps">true で作り物の Present の取得元を渡し、FPS の計測をオンにする(本物の ETW は使わない)。</param>
    public static DemoHost Create(int seconds = 600, Action<AppSettings>? configure = null, bool withMotherboard = true, bool pawnIo = true, bool onBattery = false,
        bool fps = false, bool fpsUnavailable = false)
    {
        // 画面にフォルダの場所が出る所があるので、利用者の名前を含まない共用のフォルダの下に置く
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "RigSightDemo", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var clock = new DemoClock { UtcNow = Origin };
        var env = new AppEnvironment(
            new AppPaths(root), clock, Logger.None,
            new DemoSensorSource(Origin, withMotherboard),
            new DemoStaticInfo { PawnIoInstalled = pawnIo },
            new DemoProcessSource(),
            () => new PowerSnapshot(onBattery ? PowerLine.Battery : PowerLine.Ac, onBattery),
            () => clock.UtcNow,
            action => action(),
            Presents: fps ? new DemoPresentFeed(clock) { Unavailable = fpsUnavailable } : null);
        var services = new AppServices(env);
        var s = services.Settings;

        // 見本として: マザーボードの温度を選んであり、CPU 温度のルールが有効で、プロセスと電力量のカードがある
        s.Representatives[RoleIds.MotherboardTemperature] = "/lpc/nct0000/temperature/2";
        s.Aliases["/lpc/nct0000/fan/1"] = "CPU ファン";
        s.Aliases["/lpc/nct0000/fan/2"] = "ケースファン";
        s.Alerts.Add(new AlertRule { Enabled = true, Sensor = RoleIds.CpuTemperature, Comparison = Comparison.GreaterOrEqual, Threshold = 90, Clear = 85, SustainSeconds = 10 });
        s.Alerts.Add(new AlertRule { Enabled = true, Sensor = RoleIds.GpuTemperature, Comparison = Comparison.GreaterOrEqual, Threshold = 72, Clear = 68, SustainSeconds = 5 });
        s.Mini.Sensors = [RoleIds.CpuTemperature, RoleIds.CpuLoad, RoleIds.GpuTemperature, RoleIds.GpuLoad];
        s.Energy.PricePerKwh = 31;
        s.AutoSession.Enabled = false;
        // 撮影の道具が当てたスキンを設定にも入れる(メインウィンドウが設定のスキンを当て直すため)
        s.Skin = RigSight.App.Themes.SkinManager.Current.Id;
        s.Mode = RigSight.App.Themes.SkinManager.Current.Mode;
        s.Fps.Enabled = fps;
        configure?.Invoke(s);
        services.Commit();
        services.StartSynchronously();
        services.Commit();

        var host = new DemoHost(services, clock);
        Created.Add((services, root));
        Last = host;
        for (var i = 0; i < seconds; i++)
        {
            if (i == 50)
            {
                services.Sessions.Start("夜のひと試合", isAuto: false);
            }
            if (i == 200)
            {
                services.AddMarker("ボス戦");
            }
            if (i == 345)
            {
                services.Sessions.Stop(SessionEndReason.Manual);
            }
            if (i == 420)
            {
                services.Sessions.Start(null, isAuto: false);
            }
            host.Step();
        }
        return host;
    }

    /// <summary>1 秒進めて、1回ぶん取得する。</summary>
    public void Step()
    {
        Clock.UtcNow = Clock.UtcNow.AddSeconds(1);
        Services.PumpOnce();
    }

    /// <summary>メインウィンドウを作り(表示はしない)、そのページへ移る。</summary>
    public ShellController Shell(PageId page, object? arg = null)
    {
        var shell = new ShellController(Services);
        shell.Window.Go(page, arg);
        Page = (shell.Window.FindName("PageHost") as System.Windows.Controls.ContentControl)?.Content as IPage;
        if (Services.Hub.Latest is { } latest)
        {
            // 表示中のページに最新の値を1回渡す(ウィンドウを出していないので自動では届かない)
            Page?.OnShown(arg);
            Page?.OnSample(latest);
        }
        return shell;
    }

    /// <summary>1 秒進めて、開いているページにも値を渡す(動く画像の1コマぶん)。</summary>
    public void StepPage()
    {
        Step();
        if (Services.Hub.Latest is { } latest)
        {
            Page?.OnSample(latest);
        }
    }
}
