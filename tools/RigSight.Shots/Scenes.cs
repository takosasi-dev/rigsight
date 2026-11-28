// 撮る場面の一覧。場面は「要素を作る関数」と大きさで、窓は作らない(Window は中身だけを取り出して使う)。
// 担当ごとの場面は Scenes.<名前>.cs の partial のメソッドに足す。
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Shell;
using RigSight.Core.Settings;
using RigSight.Shots.Demo;

namespace RigSight.Shots;

/// <param name="AllSkins">shots all のときに全部のスキンで撮る。false なら Fluent のダークだけ。</param>
/// <param name="Transparent">透明な窓の場面(オーバーレイなど)。壁紙の色の上に描く。</param>
public sealed record Scene(string Name, int Width, int Height, string Description, Func<FrameworkElement> Build)
{
    public bool AllSkins { get; init; } = true;
    public bool Transparent { get; init; }
    public Action<FrameworkElement>? AfterLayout { get; init; }
    /// <summary>この PC の実物のセンサーを読む場面(shots all では撮らない。画像は外に出さない)。</summary>
    public bool RealSensors { get; init; }
}

public static partial class Scenes
{
    public static List<Scene> All()
    {
        var list = new List<Scene>
        {
            new("shell", 1280, 860, "メインウィンドウの枠(仮のページ)", () => Page(PageId.Dashboard)) { AllSkins = false },
        };
        AddGallery(list);
        AddDashboard(list);
        AddDetail(list);
        AddHistory(list);
        AddAlertsSessions(list);
        AddSettings(list);
        AddOverlay(list);
        AddReadme(list);
        foreach (var page in new[] { PageId.Dashboard, PageId.Topology, PageId.Cpu, PageId.Gpu, PageId.Memory, PageId.Storage, PageId.Motherboard })
        {
            list.Add(new Scene("real-" + page.ToString().ToLowerInvariant(), 1280, 860, "この PC の実物のセンサーで開いた画面(確認用。管理者でなくても読める範囲)", () => RealPage(page)) { AllSkins = false, RealSensors = true });
        }
        return list;
    }

    static partial void AddGallery(List<Scene> list);
    static partial void AddDashboard(List<Scene> list);
    static partial void AddDetail(List<Scene> list);
    static partial void AddHistory(List<Scene> list);
    static partial void AddAlertsSessions(List<Scene> list);
    static partial void AddSettings(List<Scene> list);
    static partial void AddOverlay(List<Scene> list);

    /// <summary>作り物の環境でメインウィンドウを組み立て、そのページを開いた中身を返す。</summary>
    /// <param name="configure">値を進める前に設定を変える。</param>
    /// <param name="after">ページを開いた後に、ページや部品を操作する(編集モードに入れる、など)。</param>
    public static FrameworkElement Page(PageId page, object? arg = null, Action<AppSettings>? configure = null,
        Action<DemoHost, ShellController>? after = null, bool withMotherboard = true, bool pawnIo = true, int seconds = 600)
    {
        var host = DemoHost.Create(seconds, configure, withMotherboard, pawnIo);
        var shell = host.Shell(page, arg);
        after?.Invoke(host, shell);
        return ContentOf(shell.Window);
    }

    /// <summary>この PC の実物のセンサー源で組み立てて、数回読んでからページを開く(起動の中身の確認用)。</summary>
    public static FrameworkElement RealPage(PageId page)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "RigSightDemo", "real-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var clock = new RigSight.Core.Model.SystemClock();
        var log = Serilog.Core.Logger.None;
        var env = new RigSight.App.Services.AppEnvironment(
            new RigSight.Core.Infra.AppPaths(root), clock, log,
            new RigSight.Sensors.LhmSensorSource(log), new RigSight.Sensors.StaticInfoReader(log), new RigSight.Sensors.Native.SystemProcesses(),
            RigSight.Sensors.PowerStatusReader.Read, () => clock.UtcNow, action => action());
        var services = new RigSight.App.Services.AppServices(env);
        DemoHost.Register(services, root);
        services.Settings.Skin = RigSight.App.Themes.SkinManager.Current.Id;
        services.Settings.Mode = RigSight.App.Themes.SkinManager.Current.Mode;
        services.StartSynchronously();
        for (var i = 0; i < 4; i++)
        {
            services.PumpOnce();
            Thread.Sleep(1000);
        }
        services.PumpOnce();
        var shell = new ShellController(services);
        shell.Window.Go(page);
        var content = (shell.Window.FindName("PageHost") as ContentControl)?.Content as IPage;
        content?.OnShown(null);
        if (services.Hub.Latest is { } latest)
        {
            content?.OnSample(latest);
        }
        return ContentOf(shell.Window);
    }

    /// <summary>Window を表示せずに、その中身だけを取り出す。</summary>
    public static FrameworkElement ContentOf(Window window)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        // ウィンドウに付けた書体・文字の色を、取り出した中身にも付ける
        return new ContentControl
        {
            Content = content,
            FontFamily = window.FontFamily,
            FontSize = window.FontSize,
            Foreground = window.Foreground,
            Focusable = false,
        };
    }
}
