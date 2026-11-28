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
