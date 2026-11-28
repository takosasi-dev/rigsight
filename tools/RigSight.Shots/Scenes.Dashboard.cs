// 担当 F の場面: ダッシュボード(全スキン・狭い幅・ノート PC・足したカード・編集モード・1区分の取得失敗)。
// 取得失敗の場面だけは、作り物のセンサー源を包んで GPU の Open を失敗にするため、作り物の環境をここで組む。
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Pages;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.App.Themes;
using RigSight.Core.Catalog;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using RigSight.Shots.Demo;
using Serilog.Core;

namespace RigSight.Shots;

public static partial class Scenes
{
    static partial void AddDashboard(List<Scene> list)
    {
        list.Add(new Scene("dashboard", 1280, 860, "ダッシュボード(初期の5枚)", () => Page(PageId.Dashboard)));
        list.Add(new Scene("dashboard-narrow", 1024, 700, "ダッシュボード(最小の幅。右の列が下に回る。マザーボードの温度は未設定)",
            () => Page(PageId.Dashboard, configure: s =>
            {
                s.Representatives.Remove(RoleIds.MotherboardTemperature);
            })) { AllSkins = false });
        list.Add(new Scene("dashboard-laptop", 1280, 860, "ダッシュボード(マザーボードのセンサーが無い PC)",
            () => Page(PageId.Dashboard, withMotherboard: false)) { AllSkins = false });
        list.Add(new Scene("dashboard-extras", 1280, 1400, "ダッシュボード(重いプロセス・電力量の目安・自由なカードを足した。マザーボードの温度は未設定)",
            () => Page(PageId.Dashboard, configure: s =>
            {
                AddExtras(s);
                s.Representatives.Remove(RoleIds.MotherboardTemperature);
            })) { AllSkins = false });
        list.Add(new Scene("dashboard-edit", 1280, 860, "ダッシュボードの編集(CPU のカードを選んだ)",
            () => Page(PageId.Dashboard, after: (_, shell) =>
            {
                var page = DashboardOf(shell);
                page.EnterEdit();
                page.SelectCard("cpu");
            })) { AllSkins = false });
        list.Add(new Scene("dashboard-edit-narrow", 1024, 700, "ダッシュボードの編集(最小の幅。カードの中で値の列がグラフの上に回る)",
            () => Page(PageId.Dashboard, after: (_, shell) =>
            {
                var page = DashboardOf(shell);
                page.EnterEdit();
                page.SelectCard("gpu");
            })) { AllSkins = false });
        DashboardPage? scrolled = null;
        list.Add(new Scene("dashboard-narrow-bottom", 1024, 700, "ダッシュボード(最小の幅で下までスクロールした所。右の列が左の列の下にある)",
            () => Page(PageId.Dashboard, configure: s =>
            {
                s.Representatives.Remove(RoleIds.MotherboardTemperature);
            }, after: (_, shell) => scrolled = DashboardOf(shell)))
        {
            AllSkins = false,
            AfterLayout = _ => ((ScrollViewer)scrolled!.FindName("CardsScroll")).ScrollToEnd(),
        });
        list.Add(new Scene("dashboard-failed", 1280, 860, "ダッシュボード(GPU の区分が取得失敗)",
            () => ManualDashboard(new FailingSource(new DemoSensorSource(DemoHost.Origin), [DeviceKind.Gpu], FailReason), start: true)) { AllSkins = false });
        list.Add(new Scene("dashboard-all-failed", 1280, 860, "ダッシュボード(全区分が取得失敗)",
            () => ManualDashboard(new FailingSource(new DemoSensorSource(DemoHost.Origin), Enum.GetValues<DeviceKind>(), FailReason), start: true)) { AllSkins = false });
        list.Add(new Scene("dashboard-loading", 1280, 860, "ダッシュボード(センサーの読み込み前)",
            () => ManualDashboard(new DemoSensorSource(DemoHost.Origin), start: false)) { AllSkins = false });
        list.Add(new Scene("dashboard-full", 1280, 2000, "ダッシュボード(上限の 12 枚。自由なカードに値の無いセンサーと長い題を入れた)",
            () => Page(PageId.Dashboard, configure: AddTwelve)) { AllSkins = false });
        list.Add(new Scene("dashboard-edit-long", 1280, 860, "ダッシュボードの編集(値の多い自由なカードを選んだ。右のパネルが長い)",
            () => Page(PageId.Dashboard, configure: AddTwelve, after: (_, shell) =>
            {
                var page = DashboardOf(shell);
                page.EnterEdit();
                page.SelectCard(ManyId);
            })) { AllSkins = false });
        list.Add(new Scene("dashboard-edit-filter", 1280, 860, "ダッシュボードの編集(右のパネルの値を「core #1」で絞った)",
            () => Page(PageId.Dashboard, configure: AddTwelve, after: (_, shell) =>
            {
                var page = DashboardOf(shell);
                page.EnterEdit();
                page.SelectCard(ManyId);
                page.FilterPanel("core #1");
            })) { AllSkins = false });
    }

    private const string ManyId = "custom-00000000-0000-0000-0000-0000000000a2";

    /// <summary>カードを上限の 12 枚にする(初期の5枚・重いプロセス・電力量の目安・自由なカード5枚)。</summary>
    private static void AddTwelve(AppSettings s)
    {
        AddExtras(s);
        var cards = s.Dashboard.Cards;
        cards.Add(new DashboardCard
        {
            Id = ManyId,
            Kind = CardKind.Custom,
            Title = "CPU と GPU の電力とクロック",
            Form = CardForm.Number,
            Big = [RoleIds.CpuPower, RoleIds.GpuPower],
            Small = [RoleIds.CpuClock, RoleIds.GpuVramUsed, RoleIds.GpuHotSpot, RoleIds.CpuLoad, RoleIds.GpuLoad, RoleIds.MemoryLoad],
        });
        cards.Add(new DashboardCard
        {
            Id = SettingsDefaults.NewCardId(),
            Kind = CardKind.Custom,
            Title = "値の無いセンサー",
            Form = CardForm.Number,
            Big = [RoleIds.CpuTemperature, "/lpc/nct0000/temperature/3"],
            Small = ["/lpc/nct0000/temperature/3"],
        });
        cards.Add(new DashboardCard
        {
            Id = SettingsDefaults.NewCardId(),
            Kind = CardKind.Custom,
            Title = "Fans",
            Form = CardForm.Number,
            Big = [RoleIds.MotherboardFans],
        });
        cards.Add(new DashboardCard
        {
            Id = SettingsDefaults.NewCardId(),
            Kind = CardKind.Custom,
            Title = "GPU だけ",
            Form = CardForm.Graph,
            Big = [RoleIds.GpuTemperature],
            Series = [RoleIds.GpuTemperature, RoleIds.GpuLoad],
            RangeSeconds = 600,
        });
    }

    /// <summary>撮っているスキンを設定にも入れる(自前で組む環境だけ。DemoHost の場面は道具が入れる)。</summary>
    private static void SameSkin(AppSettings s)
    {
        s.Skin = SkinManager.Current.Id;
        s.Mode = SkinManager.Current.Mode;
    }

    private static void AddExtras(AppSettings s)
    {
        var cards = SettingsDefaults.Cards();
        cards.Add(new DashboardCard { Id = SettingsDefaults.NewCardId(), Kind = CardKind.Processes, Form = CardForm.Number });
        cards.Add(new DashboardCard { Id = SettingsDefaults.NewCardId(), Kind = CardKind.Energy, Form = CardForm.Number });
        cards.Add(new DashboardCard
        {
            Id = SettingsDefaults.NewCardId(),
            Kind = CardKind.Custom,
            Title = "ゲーム用",
            Form = CardForm.Graph,
            Big = [RoleIds.CpuTemperature, RoleIds.GpuTemperature],
            Small = [RoleIds.GpuHotSpot, RoleIds.CpuPower, RoleIds.GpuPower],
            Series = [RoleIds.CpuTemperature, RoleIds.GpuTemperature],
            RangeSeconds = 300,
        });
        s.Dashboard.Cards = cards;
    }

    private static DashboardPage DashboardOf(ShellController shell) =>
        (DashboardPage)((ContentControl)shell.Window.FindName("PageHost")).Content;

    private const string FailReason = "センサーを開けませんでした(例外の1行目)";

    /// <summary>センサー源を差し替えた作り物の環境でダッシュボードを開く。start が false なら取得を始める前(読み込み中)のまま。</summary>
    private static FrameworkElement ManualDashboard(ISensorSource source, bool start)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "RigSightDemo", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var clock = new DemoClock { UtcNow = DemoHost.Origin };
        var env = new AppEnvironment(
            new AppPaths(root), clock, Logger.None,
            source,
            new DemoStaticInfo(), new DemoProcessSource(),
            () => new PowerSnapshot(PowerLine.Ac, false), () => clock.UtcNow, action => action());
        var services = new AppServices(env);
        DemoHost.Register(services, root);
        SameSkin(services.Settings);
        services.Settings.Representatives[RoleIds.MotherboardTemperature] = "/lpc/nct0000/temperature/2";
        services.Settings.AutoSession.Enabled = false;
        services.Commit();
        if (start)
        {
            services.StartSynchronously();
            services.Commit();
            for (var i = 0; i < 180; i++)
            {
                clock.UtcNow = clock.UtcNow.AddSeconds(1);
                services.PumpOnce();
            }
        }
        var shell = new ShellController(services);
        shell.Window.Go(PageId.Dashboard);
        var page = DashboardOf(shell);
        page.OnShown(null);
        if (services.Hub.Latest is { } latest)
        {
            page.OnSample(latest);
        }
        return ContentOf(shell.Window);
    }

    /// <summary>作り物のセンサー源を包み、選んだ区分の Open を失敗にする(その区分のセンサーは出さない)。</summary>
    private sealed class FailingSource(ISensorSource inner, IReadOnlyCollection<DeviceKind> failed, string reason) : ISensorSource
    {
        private IReadOnlyList<SensorInfo> _sensors = [];

        public IReadOnlyList<SensorInfo> Sensors => _sensors;

        public IReadOnlyList<DeviceStatus> Open() => Mark(inner.Open());

        public IReadOnlyList<DeviceStatus> Rescan() => Mark(inner.Rescan());

        public SampleBatch Read(DateTime utcNow)
        {
            var batch = inner.Read(utcNow);
            var keep = _sensors.Select(s => s.Key).ToHashSet();
            return batch with { Values = batch.Values.Where(p => keep.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value) };
        }

        public void Dispose() => inner.Dispose();

        private IReadOnlyList<DeviceStatus> Mark(IReadOnlyList<DeviceStatus> statuses)
        {
            _sensors = [.. inner.Sensors.Where(s => !failed.Contains(s.Device))];
            return [.. statuses.Select(s => failed.Contains(s.Device) ? s with { Opened = false, ErrorFirstLine = reason } : s)];
        }
    }
}
