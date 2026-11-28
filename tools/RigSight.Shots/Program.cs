// 画面を、窓を出さずに PNG にする道具。見た目の確認と README の画像に使う。管理者は要らない。
// 使い方: shots list | shots <場面> [--skin <名前>] [--mode Dark|Light] [--out <フォルダ>] [--scale 1] | shots all
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RigSight.App.Themes;
using RigSight.Core.Settings;
using RigSight.Shots;
using Serilog;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Length == 0)
        {
            Console.Error.WriteLine("使い方: shots list | shots <場面> [--skin <名前>] [--mode Dark|Light] [--out <フォルダ>] [--scale 1] | shots all");
            return 2;
        }

        // 窓は作らない。アプリの資源(スタイル・アイコン)だけを読み込む
        var app = new RigSight.App.App();
        app.InitializeComponent();

        var scenes = Scenes.All();
        Scenes.AddFps(scenes);
        if (args[0] == "list")
        {
            foreach (var s in scenes)
            {
                Console.WriteLine($"{s.Name,-24} {s.Width} x {s.Height}  {s.Description}");
            }
            return 0;
        }

        var outDir = Option(args, "--out") ?? "shots-out";
        // --text-scale 1.5 で、Windows の「テキストのサイズ」150% のときの見え方を撮る
        if (Option(args, "--text-scale") is { } textScale)
        {
            SkinManager.TextScaleOverride = double.Parse(textScale, CultureInfo.InvariantCulture);
        }
        var scale = double.Parse(Option(args, "--scale") ?? "1", CultureInfo.InvariantCulture);
        Directory.CreateDirectory(outDir);

        if (args[0] == "all")
        {
            foreach (var palette in SkinPalettes.All)
            {
                foreach (var s in scenes.Where(s => s.AllSkins && !s.RealSensors))
                {
                    Shoot(s, palette.Id, palette.Mode, outDir, scale);
                }
            }
            foreach (var s in scenes.Where(s => !s.AllSkins && !s.RealSensors))
            {
                Shoot(s, SkinId.Fluent, SkinMode.Dark, outDir, scale);
            }
            return 0;
        }

        if (args[0] == "perf")
        {
            return Perf(int.Parse(Option(args, "--seconds") ?? "120", CultureInfo.InvariantCulture), args.Contains("--dashboard"));
        }

        if (args[0] == "host-smoke")
        {
            return HostSmoke(outDir);
        }

        if (args[0] == "tray-smoke")
        {
            return TraySmoke(outDir);
        }

        if (args[0] == "gif" && args.Length >= 2)
        {
            var target = scenes.FirstOrDefault(s => s.Name == args[1]);
            if (target is null)
            {
                Console.Error.WriteLine($"場面「{args[1]}」はありません");
                return 2;
            }
            return Gif(target, args, outDir);
        }

        var scene = scenes.FirstOrDefault(s => s.Name == args[0]);
        if (scene is null)
        {
            Console.Error.WriteLine($"場面「{args[0]}」はありません。shots list で一覧を出せます");
            return 2;
        }
        var skin = Enum.Parse<SkinId>(Option(args, "--skin") ?? "Fluent", ignoreCase: true);
        var mode = Enum.Parse<SkinMode>(Option(args, "--mode") ?? "Dark", ignoreCase: true);
        Shoot(scene, skin, mode, outDir, scale);
        return 0;
    }

    /// <summary>場面の中の1つの要素を、値を進めながら何コマか撮って、繰り返す GIF にする。</summary>
    private static int Gif(Scene scene, string[] args, string outDir)
    {
        var skin = Enum.Parse<SkinId>(Option(args, "--skin") ?? "Fluent", ignoreCase: true);
        var mode = Enum.Parse<SkinMode>(Option(args, "--mode") ?? "Dark", ignoreCase: true);
        var frames = int.Parse(Option(args, "--frames") ?? "40", CultureInfo.InvariantCulture);
        var step = int.Parse(Option(args, "--step") ?? "1", CultureInfo.InvariantCulture);
        var delay = int.Parse(Option(args, "--delay") ?? "12", CultureInfo.InvariantCulture);
        var host = Prepare(scene, skin, mode);
        var demo = RigSight.Shots.Demo.DemoHost.Last ?? throw new InvalidOperationException("この場面は作り物の環境を使っていません");
        var target = Option(args, "--element") is { } id ? FindById(host, id) ?? host : host;
        var origin = target.TransformToAncestor(host).Transform(new Point(0, 0));
        var crop = new Int32Rect((int)origin.X, (int)origin.Y, (int)target.ActualWidth, (int)target.ActualHeight);
        var list = new List<BitmapSource>();
        for (var i = 0; i < frames; i++)
        {
            for (var s = 0; s < step; s++)
            {
                demo.StepPage();
            }
            host.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var bitmap = new RenderTargetBitmap(scene.Width, scene.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);
            var cropped = new CroppedBitmap(bitmap, crop);
            cropped.Freeze();
            list.Add(cropped);
        }
        var path = Path.Combine(outDir, (Option(args, "--name") ?? scene.Name) + ".gif");
        GifWriter.Save(list, path, delay);
        Console.WriteLine(path);
        RigSight.Shots.Demo.DemoHost.CleanupAll();
        return 0;
    }

    /// <summary>
    /// トレイ(通知領域のアイコン)を、作り物のデータで実際に作って 1 秒で消す。配布する exe の起動直後の経路の確認用。
    /// 通知領域に小さいアイコンが一瞬出るだけで、窓も通知も出さない。ホットキーは登録しない。
    /// </summary>
    private static int TraySmoke(string outDir)
    {
        SkinManager.Apply(Application.Current.Resources, SkinId.Fluent, SkinMode.Dark, windowsHighContrast: false);
        var demo = RigSight.Shots.Demo.DemoHost.Create(30);
        var shell = new RigSight.App.Shell.ShellController(demo.Services);
        var overlay = new RigSight.App.Windows.OverlayController(demo.Services);
        var mini = new RigSight.App.Windows.MiniController(demo.Services);
        var tray = new RigSight.App.Tray.TrayHost(demo.Services, shell, overlay, mini, () => { });
        try
        {
            for (var i = 0; i < 3; i++)
            {
                demo.Step();
                var frame = new System.Windows.Threading.DispatcherFrame();
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            Console.WriteLine("tray-smoke: ok");
        }
        finally
        {
            tray.Dispose();
            RigSight.Shots.Demo.DemoHost.CleanupAll();
        }
        return 0;
    }

    /// <summary>
    /// 配布する exe と同じ順番をなぞる確認。先にメインウィンドウとトレイを作り(センサーはまだ 0 個)、
    /// その後で実物のセンサーを別スレッドで読み始め、UI へは Dispatcher 経由で渡す。全ページを開き、再スキャンも1回行う。
    /// 窓は表示しない。ホットキーは登録しない。通知は出さない。applog に Error 以上が出たら失敗にする。
    /// </summary>
    private static int HostSmoke(string outDir)
    {
        SkinManager.Apply(Application.Current.Resources, SkinId.Fluent, SkinMode.Dark, windowsHighContrast: false);
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "RigSightDemo", "host-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var paths = new RigSight.Core.Infra.AppPaths(root);
        var log = new Serilog.LoggerConfiguration()
            .WriteTo.File(Path.Combine(paths.AppLogFolder, "rigsight-.log"), rollingInterval: Serilog.RollingInterval.Day, retainedFileCountLimit: 14, shared: true)
            .CreateLogger();
        var clock = new RigSight.Core.Model.SystemClock();
        var env = new RigSight.App.Services.AppEnvironment(paths, clock, log,
            new RigSight.Sensors.LhmSensorSource(log), new RigSight.Sensors.StaticInfoReader(log), new RigSight.Sensors.Native.SystemProcesses(),
            RigSight.Sensors.PowerStatusReader.Read, () => RigSight.App.Native.InputNative.LastInputUtc(clock.UtcNow), a => dispatcher.BeginInvoke(a));
        var services = new RigSight.App.Services.AppServices(env);
        var shell = new RigSight.App.Shell.ShellController(services);
        var overlay = new RigSight.App.Windows.OverlayController(services);
        var mini = new RigSight.App.Windows.MiniController(services);
        var tray = new RigSight.App.Tray.TrayHost(services, shell, overlay, mini, () => { });
        var samples = 0;
        RigSight.App.Shell.IPage? Current() => (shell.Window.FindName("PageHost") as ContentControl)?.Content as RigSight.App.Shell.IPage;
        // 窓を出していないので、表示中のページへの受け渡しはここで代わりに行う
        services.UiSample += batch =>
        {
            samples++;
            Current()?.OnSample(batch);
        };
        static void Pump(int ms)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        var code = 0;
        try
        {
            Current()?.OnShown(null);
            services.Start();
            Pump(3500);
            foreach (var page in Enum.GetValues<RigSight.App.Shell.PageId>())
            {
                shell.Window.Go(page);
                Current()?.OnShown(null);
                Pump(700);
            }
            services.Rescan();
            Pump(3500);
            shell.Window.Go(RigSight.App.Shell.PageId.Dashboard);
            Current()?.OnShown(null);
            Pump(1500);
            Console.WriteLine($"host-smoke: センサー {services.Hub.Sensors.Count} 個、UI に届いた取得 {samples} 回、仕様の読み込み {services.StaticLoaded}、PawnIO {services.PawnIo.Installed}");

            var content = RigSight.Shots.Scenes.ContentOf(shell.Window);
            var host = new Border { Width = 1280, Height = 860, Background = (Brush)Application.Current.Resources["Brush.Bg"], Child = content };
            host.Measure(new Size(1280, 860));
            host.Arrange(new Rect(0, 0, 1280, 860));
            host.UpdateLayout();
            Pump(300);
            var bitmap = new RenderTargetBitmap(1280, 860, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var png = Path.Combine(outDir, "host-smoke.png");
            using (var stream = File.Create(png))
            {
                encoder.Save(stream);
            }
            Console.WriteLine(png);
            if (samples < 3 || services.Hub.Sensors.Count == 0)
            {
                Console.WriteLine("host-smoke: 取得が UI に届いていません");
                code = 1;
            }
        }
        finally
        {
            tray.Dispose();
            services.Dispose();
            log.Dispose();
        }
        foreach (var file in Directory.GetFiles(paths.AppLogFolder))
        {
            foreach (var line in File.ReadAllLines(file))
            {
                if (line.Contains("[ERR]") || line.Contains("[FTL]"))
                {
                    Console.WriteLine("applog: " + line);
                    code = 1;
                }
            }
            Console.WriteLine($"applog: {File.ReadAllLines(file).Length} 行");
        }
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // 消せなくても確認は済んでいる
        }
        Console.WriteLine(code == 0 ? "host-smoke: ok" : "host-smoke: NG");
        return code;
    }
    /// <summary>
    /// 常駐中の重さを測る(仕様書 NFR-1・NFR-2 の目安)。実物のセンサーを 1000 ms 間隔で読み、ログも書く。
    /// 窓は表示しない。--dashboard を付けると、ダッシュボードのページにも毎回値を渡して描き直させる。
    /// 測るのはこの撮影の道具のプロセスなので、本体の exe そのものの値ではない(管理者でない状態で読める範囲)。
    /// </summary>
    private static int Perf(int seconds, bool dashboard)
    {
        SkinManager.Apply(Application.Current.Resources, SkinId.Fluent, SkinMode.Dark, windowsHighContrast: false);
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "RigSightDemo", "perf-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var log = Serilog.Core.Logger.None;
        var clock = new RigSight.Core.Model.SystemClock();
        var env = new RigSight.App.Services.AppEnvironment(new RigSight.Core.Infra.AppPaths(root), clock, log,
            new RigSight.Sensors.LhmSensorSource(log), new RigSight.Sensors.StaticInfoReader(log), new RigSight.Sensors.Native.SystemProcesses(),
            RigSight.Sensors.PowerStatusReader.Read, () => clock.UtcNow, a => dispatcher.BeginInvoke(a));
        var services = new RigSight.App.Services.AppServices(env);
        var shell = new RigSight.App.Shell.ShellController(services);
        var overlay = new RigSight.App.Windows.OverlayController(services);
        var mini = new RigSight.App.Windows.MiniController(services);
        var tray = new RigSight.App.Tray.TrayHost(services, shell, overlay, mini, () => { });
        var samples = 0;
        Border? host = null;
        if (dashboard)
        {
            shell.Window.Go(RigSight.App.Shell.PageId.Dashboard);
            var page = (shell.Window.FindName("PageHost") as ContentControl)?.Content as RigSight.App.Shell.IPage;
            page?.OnShown(null);
            host = new Border { Width = 1280, Height = 860, Child = RigSight.Shots.Scenes.ContentOf(shell.Window) };
            host.Measure(new Size(1280, 860));
            host.Arrange(new Rect(0, 0, 1280, 860));
            services.UiSample += batch =>
            {
                page?.OnSample(batch);
                // 窓を出していないので、描き直しの分をここで走らせる
                host.UpdateLayout();
                var bitmap = new RenderTargetBitmap(1280, 860, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(host);
            };
        }
        services.UiSample += _ => samples++;
        static void Pump(int ms)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        try
        {
            services.Start();
            // 最初の読み込み(センサーを開く・仕様を読む)は測らない
            Pump(8000);
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            var cpu0 = me.TotalProcessorTime;
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var samples0 = samples;
            long peak = 0;
            for (var i = 0; i < seconds; i += 5)
            {
                Pump(5000);
                me.Refresh();
                peak = Math.Max(peak, me.WorkingSet64);
            }
            me.Refresh();
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalSeconds;
            var cpu = (me.TotalProcessorTime - cpu0).TotalSeconds;
            var cores = Environment.ProcessorCount;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"perf: {(dashboard ? "ダッシュボードの描き直しあり" : "常駐だけ(画面なし)")} / {elapsed:F0} 秒 / 取得 {samples - samples0} 回 / CPU 時間 {cpu:F2} 秒 / 全論理 CPU({cores} 個)に対して {cpu / elapsed / cores * 100:F2} % / 1コアに対して {cpu / elapsed * 100:F1} % / ワーキングセットの最大 {peak / 1048576.0:F0} MB"));
            Console.WriteLine($"perf: 取得の所要時間 {services.Hub.Health.P95Ms:F1} ms(直近 60 回の p95)");
        }
        finally
        {
            tray.Dispose();
            services.Dispose();
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // 消せなくても計測は済んでいる
            }
        }
        return 0;
    }
    private static FrameworkElement? FindById(DependencyObject root, string automationId)
    {
        if (root is FrameworkElement fe && System.Windows.Automation.AutomationProperties.GetAutomationId(fe) == automationId)
        {
            return fe;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindById(VisualTreeHelper.GetChild(root, i), automationId) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private static string? Option(string[] a, string name)
    {
        var i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private static void Shoot(Scene scene, SkinId skin, SkinMode mode, string outDir, double scale)
    {
        var host = Prepare(scene, skin, mode);
        var bitmap = new RenderTargetBitmap((int)(scene.Width * scale), (int)(scene.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var suffix = SkinPalettes.SupportsLight(skin) ? $"{skin}-{mode}" : skin.ToString();
        var path = Path.Combine(outDir, $"{scene.Name}_{suffix}.png");
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }
        Console.WriteLine(path);
        RigSight.Shots.Demo.DemoHost.CleanupAll();
    }

    /// <summary>場面を作って、窓なしで配置まで済ませた入れ物を返す。</summary>
    private static Border Prepare(Scene scene, SkinId skin, SkinMode mode)
    {
        // Windows のハイコントラストは見ない(撮る PC の設定に左右されないようにする)
        SkinManager.Apply(Application.Current.Resources, skin, mode, windowsHighContrast: false);
        var element = scene.Build();
        var host = new Border
        {
            Width = scene.Width,
            Height = scene.Height,
            Background = (Brush)Application.Current.Resources[scene.Transparent ? "Brush.Preview.Wall" : "Brush.Bg"],
            Child = element,
        };
        TextOptions.SetTextFormattingMode(host, TextFormattingMode.Display);
        host.Measure(new Size(scene.Width, scene.Height));
        host.Arrange(new Rect(0, 0, scene.Width, scene.Height));
        host.UpdateLayout();
        scene.AfterLayout?.Invoke(element);
        host.UpdateLayout();
        // 読み込み後に走る処理(Loaded・Dispatcher に積まれた更新)を流す
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        host.UpdateLayout();
        return host;
    }
}
