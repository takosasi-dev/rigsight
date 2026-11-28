// 履歴のページ(SCR-04)の場面。直近 1 時間のグラフと目印・散布図・ログに無い値の案内・任意の範囲・ログが無いとき。
// 読み込みは裏のスレッドなので、配置の後に終わるまで待ってから撮る。
using RigSight.App.Pages;
using RigSight.App.Shell;
using RigSight.Core.Catalog;
using RigSight.Core.Settings;
using RigSight.Shots.Demo;

namespace RigSight.Shots;

public static partial class Scenes
{
    static partial void AddHistory(List<Scene> list)
    {
        HistoryPage? page = null;
        void Wait(System.Windows.FrameworkElement _) => page?.WaitForLoad();
        var keep = DetailHistoryShots.KeepSkin;

        // 書きかけのログを書き出してから、ページに読み直させる
        void Prepare(DemoHost host, ShellController shell)
        {
            host.Services.LogWriter.Flush();
            page = DetailHistoryShots.PageOf<HistoryPage>(shell);
            page?.OnShown(null);
        }

        list.Add(new("history", 1280, 860, "履歴(直近 1 時間・CPU 温度と GPU 温度と CPU 使用率・目印)",
            () => Page(PageId.History, seconds: 3600, configure: keep(null), after: (host, shell) =>
            {
                host.Services.AddMarker("設定を変えた");
                Prepare(host, shell);
                page?.SelectForShots([RoleIds.CpuTemperature, RoleIds.GpuTemperature, RoleIds.CpuLoad]);
            }))
        { AfterLayout = Wait });

        list.Add(new("history-zoom", 1280, 860, "ドラッグで拡大した後(20:31〜20:40。前の範囲に戻るボタン・秒までの時刻の軸)",
            () => Page(PageId.History, seconds: 3600, configure: keep(null), after: (host, shell) =>
            {
                Prepare(host, shell);
                page?.SelectForShots([RoleIds.CpuTemperature, RoleIds.GpuTemperature, RoleIds.CpuLoad]);
            }))
        {
            AfterLayout = _ =>
            {
                page?.WaitForLoad();
                page?.ZoomForShots(DemoHost.Origin.AddMinutes(1), DemoHost.Origin.AddMinutes(10));
                page?.WaitForLoad();
            },
        });

        list.Add(new("history-keys", 1280, 860, "キーボードで拡大した後(+ を2回・左を1回。案内の文・前の範囲に戻るボタン)",
            () => Page(PageId.History, seconds: 3600, configure: keep(null), after: (host, shell) =>
            {
                Prepare(host, shell);
                page?.SelectForShots([RoleIds.CpuTemperature, RoleIds.GpuTemperature, RoleIds.CpuLoad]);
            }))
        {
            AfterLayout = _ =>
            {
                foreach (var key in new[] { System.Windows.Input.Key.OemPlus, System.Windows.Input.Key.Add, System.Windows.Input.Key.Left })
                {
                    page?.WaitForLoad();
                    page?.ChartKey(key);
                }
                page?.WaitForLoad();
                page?.ShowKeyHintForShots();
            },
        });

        list.Add(new("history-selecting", 1280, 860, "グラフをドラッグしている途中(20:31〜20:40 の帯)",
            () => Page(PageId.History, seconds: 3600, configure: keep(null), after: (host, shell) =>
            {
                Prepare(host, shell);
                page?.SelectForShots([RoleIds.CpuTemperature, RoleIds.GpuTemperature, RoleIds.CpuLoad]);
            }))
        {
            AfterLayout = _ =>
            {
                page?.WaitForLoad();
                page?.SelectingForShots(DemoHost.Origin.AddMinutes(1), DemoHost.Origin.AddMinutes(10));
            },
        });

        list.Add(new("history-hidden", 1280, 860, "統計の表の行を押して GPU 温度の線を隠した",
            () => Page(PageId.History, seconds: 3600, configure: keep(null), after: (host, shell) =>
            {
                Prepare(host, shell);
                page?.SelectForShots([RoleIds.CpuTemperature, RoleIds.GpuTemperature, RoleIds.CpuLoad]);
            }))
        {
            AfterLayout = _ =>
            {
                page?.WaitForLoad();
                page?.HideForShots(RoleIds.GpuTemperature);
            },
        });

        list.Add(new("history-many-narrow", 1024, 700, "8 本の統計の表を拡大した後(最小の窓・長い名前。ログの対象は全部)",
            () => Page(PageId.History, seconds: 3600, configure: keep(s => s.Log.Target = LogTarget.All), after: (host, shell) =>
            {
                Prepare(host, shell);
                page?.SelectForShots([RoleIds.CpuTemperature, RoleIds.GpuTemperature, RoleIds.CpuLoad, RoleIds.GpuLoad,
                    "/intelcpu/0/temperature/0", "/intelcpu/0/load/2", "/lpc/nct0000/temperature/2", "/ram/load/0"]);
            }))
        {
            AfterLayout = _ =>
            {
                page?.WaitForLoad();
                page?.ZoomForShots(DemoHost.Origin.AddMinutes(1), DemoHost.Origin.AddMinutes(10));
                page?.WaitForLoad();
            },
        });

        list.Add(new("history-scatter", 1280, 860, "散布図(CPU 温度と CPU ファン。ログの対象は全部)",
            () => Page(PageId.History, seconds: 3600, configure: keep(s => s.Log.Target = LogTarget.All), after: (host, shell) =>
            {
                Prepare(host, shell);
                page?.ScatterForShots(RoleIds.CpuTemperature, "/lpc/nct0000/fan/1");
            }))
        { AfterLayout = Wait });

        list.Add(new("history-scatter-notlogged", 1280, 860, "散布図(CPU ファンがログに無い。ログの対象を変える案内)",
            () => Page(PageId.History, configure: keep(null), after: (host, shell) =>
            {
                Prepare(host, shell);
                page?.ScatterForShots(RoleIds.CpuTemperature, "/lpc/nct0000/fan/1");
            }))
        { AfterLayout = Wait });

        list.Add(new("history-custom", 1024, 700, "任意の範囲(セッションの「履歴のグラフで見る」から。最小の窓)",
            () => Page(PageId.History, configure: keep(null), after: (host, shell) =>
            {
                host.Services.LogWriter.Flush();
                page = DetailHistoryShots.PageOf<HistoryPage>(shell);
                page?.OnShown(new HistoryRequest(DemoHost.Origin.AddMinutes(1), DemoHost.Origin.AddMinutes(6)));
            }))
        { AfterLayout = Wait });

        list.Add(new("history-empty", 1280, 860, "履歴(ログが無い)",
            () => Page(PageId.History, configure: keep(s => s.Log.Enabled = false), after: (host, shell) => Prepare(host, shell)))
        { AfterLayout = Wait });

        list.Add(new("history-narrow", 1024, 700, "履歴(最小の窓)",
            () => Page(PageId.History, configure: keep(null), after: (host, shell) => Prepare(host, shell)))
        { AfterLayout = Wait });
    }
}
