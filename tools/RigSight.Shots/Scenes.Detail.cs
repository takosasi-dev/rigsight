// 詳細ページ(SCR-03)の場面。5区分・センサーが0個のマザーボード・区分の取得失敗・狭い窓・ストレージの推移。
// 補助は担当 G 専用のクラス(DetailHistoryShots)に置き、ほかの担当の Scenes の partial と名前がぶつからないようにする。
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Pages;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.App.Themes;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Records;
using RigSight.Core.Settings;
using RigSight.Shots.Demo;
using Serilog.Core;

namespace RigSight.Shots;

public static partial class Scenes
{
    static partial void AddDetail(List<Scene> list)
    {
        var keep = DetailHistoryShots.KeepSkin;
        list.Add(new("detail-cpu", 1280, 860, "CPU の詳細(温度と使用率のグラフ)", () => Page(PageId.Cpu, configure: keep(null))));
        list.Add(new("detail-gpu", 1280, 860, "GPU の詳細", () => Page(PageId.Gpu, configure: keep(null))));
        list.Add(new("detail-motherboard", 1280, 860, "マザーボードの詳細", () => Page(PageId.Motherboard, configure: keep(null))));
        list.Add(new("detail-memory", 1280, 860, "メモリの詳細(ハードウェアが2つ)", () => Page(PageId.Memory, configure: keep(null))));
        list.Add(new("detail-storage", 1280, 860, "ストレージの詳細(台の切り替え)", () => Page(PageId.Storage, configure: keep(null))));
        list.Add(new("detail-storage-trend", 1280, 860, "ストレージの推移(60 日ぶんの記録)",
            () => Page(PageId.Storage, configure: keep(null), after: DetailHistoryShots.SeedStorageHistory)));
        list.Add(new("detail-motherboard-empty", 1280, 860, "センサーが0個のマザーボード(ノート PC)",
            () => Page(PageId.Motherboard, configure: keep(null), withMotherboard: false)));
        list.Add(new("detail-gpu-failed", 1280, 860, "GPU の区分が取得失敗", DetailHistoryShots.FailedGpu));
        list.Add(new("detail-cpu-narrow", 1024, 700, "CPU の詳細(最小の窓。右の列が下に回る)", () => Page(PageId.Cpu, configure: keep(null))));
        list.Add(new("detail-cpu-filter", 1280, 860, "CPU の詳細(「名前で探す」に「core #1」。見出しは行が残る物だけ)",
            () => Page(PageId.Cpu, configure: keep(null), after: (_, shell) => DetailHistoryShots.PageOf<DetailPage>(shell)?.SetFilter("core #1"))));
        list.Add(new("detail-cpu-filter-none", 1280, 860, "CPU の詳細(「名前で探す」に合う行が無い)",
            () => Page(PageId.Cpu, configure: keep(null), after: (_, shell) => DetailHistoryShots.PageOf<DetailPage>(shell)?.SetFilter("fan"))) { AllSkins = false });
        list.Add(new("detail-gpu-narrow", 1024, 700, "GPU の詳細(最小の窓。長い名前と単位の切れ方)", () => Page(PageId.Gpu, configure: keep(null))) { AllSkins = false });
    }
}

internal static class DetailHistoryShots
{
    /// <summary>
    /// 撮影の道具が当てたスキンを、作り物の設定にも入れる。ShellController は設定のスキンを当て直すので、
    /// これが無いと --skin に関係なく設定の既定(Fluent のダーク)で撮れてしまう。
    /// </summary>
    public static Action<AppSettings> KeepSkin(Action<AppSettings>? more)
    {
        var (skin, mode) = (SkinManager.Current.Id, SkinManager.Current.Mode);
        return s =>
        {
            s.Skin = skin;
            s.Mode = mode;
            more?.Invoke(s);
        };
    }

    /// <summary>メインウィンドウで今開いているページ。</summary>
    public static T? PageOf<T>(ShellController shell) where T : class =>
        (shell.Window.FindName("PageHost") as ContentControl)?.Content as T;

    /// <summary>今日から 60 日ぶん、日を進めながら寿命の記録を足し、推移を開く。</summary>
    public static void SeedStorageHistory(DemoHost host, ShellController shell)
    {
        for (var day = 1; day <= 60; day++)
        {
            host.Clock.UtcNow = host.Clock.UtcNow.AddDays(1);
            host.Services.StorageHistory.Record(
            [
                new StorageReading("/nvme/0", DemoSensorSource.Ssd, 18.0 + day * 0.021 + (day % 7 == 0 ? 0.05 : 0), 97 - day / 20.0, null, 44 + day * 37 % 11),
                new StorageReading("/hdd/1", DemoSensorSource.Hdd, null, null, null, 33 + day % 3),
            ]);
        }
        PageOf<DetailPage>(shell)?.ShowTrend();
    }

    /// <summary>GPU の区分だけ開けなかった環境(DemoHost には失敗を作る口が無いので、ここで組み立てる)。</summary>
    public static FrameworkElement FailedGpu()
    {
        var root = Path.Combine(Path.GetTempPath(), "rigsight-shots", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var clock = new DemoClock { UtcNow = DemoHost.Origin };
        var env = new AppEnvironment(new AppPaths(root), clock, Logger.None,
            new GpuFailingSource(new DemoSensorSource(DemoHost.Origin)), new DemoStaticInfo(), null,
            () => new PowerSnapshot(PowerLine.Ac, false), () => clock.UtcNow, action => action());
        var services = new AppServices(env);
        KeepSkin(null)(services.Settings);
        services.Commit();
        services.StartSynchronously();
        for (var i = 0; i < 30; i++)
        {
            clock.UtcNow = clock.UtcNow.AddSeconds(1);
            services.PumpOnce();
        }
        var shell = new ShellController(services);
        shell.Window.Go(PageId.Gpu);
        // 窓を出していないので、表示と最新の値を手で渡す(DemoHost.Shell と同じ)
        var page = PageOf<DetailPage>(shell);
        page?.OnShown(null);
        if (services.Hub.Latest is { } latest)
        {
            page?.OnSample(latest);
        }
        return Scenes.ContentOf(shell.Window);
    }

    /// <summary>GPU の区分を「開けなかった」と返し、GPU のセンサーを出さない源。</summary>
    private sealed class GpuFailingSource(DemoSensorSource inner) : ISensorSource
    {
        private const string Reason = "ドライバが応答しませんでした(例)";

        public IReadOnlyList<SensorInfo> Sensors => [.. inner.Sensors.Where(s => s.Device != DeviceKind.Gpu)];

        public IReadOnlyList<DeviceStatus> Open() => Mark(inner.Open());

        public IReadOnlyList<DeviceStatus> Rescan() => Mark(inner.Rescan());

        public SampleBatch Read(DateTime utcNow)
        {
            var batch = inner.Read(utcNow);
            var keep = Sensors.Select(s => s.Key).ToHashSet();
            return batch with { Values = batch.Values.Where(p => keep.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value) };
        }

        public void Dispose() => inner.Dispose();

        private static IReadOnlyList<DeviceStatus> Mark(IReadOnlyList<DeviceStatus> statuses) =>
            [.. statuses.Select(s => s.Device == DeviceKind.Gpu ? s with { Opened = false, ErrorFirstLine = Reason } : s)];
    }
}
