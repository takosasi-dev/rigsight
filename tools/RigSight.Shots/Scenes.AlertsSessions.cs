// アラート(SCR-05)とセッションと診断(SCR-06)の場面。作り物の環境の値・ルール・セッションで撮る。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using RigSight.App.Pages;
using RigSight.App.Shell;
using RigSight.App.Themes;
using RigSight.Core.Sessions;
using RigSight.Core.Settings;
using RigSight.Shots.Demo;

namespace RigSight.Shots;

public static partial class Scenes
{
    static partial void AddAlertsSessions(List<Scene> list)
    {
        list.Add(new("alerts", 1280, 860, "アラート: ルール3つ(1つはセンサーが無い)・GPU のルールを編集中", () => HPage(PageId.Alerts,
            configure: s => AddMissingRule(s, dropExamples: true),
            after: (_, shell) => PageOf<AlertsPage>(shell)?.OpenEditor(1))));
        list.Add(new("alerts-invalid", 1280, 860, "アラート: 解除値がしきい値と矛盾している", () => HPage(PageId.Alerts,
            configure: s => AddMissingRule(s, dropExamples: true),
            after: (_, shell) =>
            {
                var page = PageOf<AlertsPage>(shell);
                page?.OpenEditor(1);
                page?.ClearBox.Text = "90";
            })) { AllSkins = false });
        list.Add(new("alerts-save-error", 1280, 860, "アラート: 保存に失敗した(一覧は保存前に戻る)", () => HPage(PageId.Alerts,
            configure: s => AddMissingRule(s, dropExamples: true),
            after: (host, shell) =>
            {
                BreakSettingsFile(host);
                var page = PageOf<AlertsPage>(shell);
                page?.ToggleRule(host.Services.Settings.Alerts[0].Id);
            })) { AllSkins = false });
        list.Add(new("alerts-new", 1280, 860, "アラート: ルールを足すパネル(しきい値は空欄)", () => HPage(PageId.Alerts,
            after: (_, shell) => PageOf<AlertsPage>(shell)?.OpenEditor(null))));
        list.Add(new("alerts-empty", 1280, 860, "アラート: ルールが無い(発報の履歴も空)", () => HPage(PageId.Alerts, configure: s => s.Alerts.Clear())));
        list.Add(new("alerts-history", 1280, 860, "アラート: 発報の履歴(GPU 温度の発報と、作り物の古い記録 40 件)", () => HPage(PageId.Alerts,
            after: (host, shell) =>
            {
                AddFakeHistory(host, 40);
                PageOf<AlertsPage>(shell)?.OnShown(null);
            })));
        list.Add(new("alerts-history-empty", 1280, 860, "アラート: ルールはあるが発報の記録はまだ無い", () => HPage(PageId.Alerts, seconds: 30)) { AllSkins = false });
        list.Add(new("alerts-narrow", 1024, 700, "アラート: 最小の幅で編集中", () => HPage(PageId.Alerts,
            after: (_, shell) => PageOf<AlertsPage>(shell)?.OpenEditor(0))) { AllSkins = false });

        list.Add(new("sessions", 1280, 860, "セッション: 記録中の帯と、保存した1つの診断", () => HPage(PageId.Sessions)));
        list.Add(new("sessions-compare", 1280, 860, "セッション: 2つを選んで比べる", () => HPage(PageId.Sessions, after: (host, shell) =>
        {
            host.Services.Sessions.Stop(SessionEndReason.Manual);
            var page = PageOf<SessionsPage>(shell);
            page?.OnShown(null);
            page?.Select([.. host.Services.Sessions.Sessions.Select(x => x.Id)]);
        })));
        list.Add(new("sessions-empty", 1280, 860, "セッション: まだ無い(名前の欄と始めるボタン)", () => HPage(PageId.Sessions, seconds: 30)));
        list.Add(new("sessions-rename", 1280, 860, "セッション: 記録中のセッションの名前を変えている", () => HPage(PageId.Sessions,
            after: (_, shell) => PageOf<SessionsPage>(shell)?.BeginActiveRename())));
        list.Add(new("sessions-stopped", 1280, 860, "セッション: 記録していない(名前を付けて始める欄)・保存した2つ", () => HPage(PageId.Sessions, after: (host, shell) =>
        {
            host.Services.Sessions.Stop(SessionEndReason.Manual);
            var page = PageOf<SessionsPage>(shell);
            page?.OnShown(null);
            page?.Select(host.Services.Sessions.Sessions[^1].Id);
        })) { AllSkins = false });
        list.Add(new("sessions-narrow", 1024, 700, "セッション: 最小の幅", () => HPage(PageId.Sessions)) { AllSkins = false });
        list.Add(new("diag-hits", 1012, 980, "診断: 当たり3つ(条件2つのカードを含む)・バッテリーの帯・VRAM の注意", () => Framed(DiagnosisOf(
            Counts(samples: 200, gpuHigh: 0, gpuLow: 150, cpuHigh: 140, cpuLow: 20, vram: null, memory: 60, hot: 40, battery: 50)))));
        list.Add(new("diag-short-none", 1012, 760, "診断: 短すぎ(上)と全部外れ(下)", () =>
        {
            var both = new StackPanel();
            both.Children.Add(DiagnosisOf(Counts(samples: 59, gpuHigh: 0, gpuLow: 0, cpuHigh: 0, cpuLow: 0, vram: 0, memory: 0, hot: 0, battery: 0)));
            var second = DiagnosisOf(Counts(samples: 120, gpuHigh: 30, gpuLow: 40, cpuHigh: 10, cpuLow: 50, vram: 5, memory: 0, hot: 0, battery: 0));
            second.Margin = new Thickness(0, 32, 0, 0);
            both.Children.Add(second);
            return Framed(both);
        }) { AllSkins = false });
    }

    /// <summary>
    /// 担当 H の場面用: 撮るスキンを設定にも写してからページを開く
    /// (ShellController が設定のスキンを当て直すので、写さないと --skin が効かない)。
    /// </summary>
    private static FrameworkElement HPage(PageId page, object? arg = null, Action<AppSettings>? configure = null,
        Action<DemoHost, ShellController>? after = null, int seconds = 600)
    {
        var skin = SkinManager.Current;
        return Page(page, arg, s =>
        {
            s.Skin = skin.Id;
            s.Mode = skin.Mode;
            configure?.Invoke(s);
        }, after, seconds: seconds);
    }

    /// <summary>例のルール(無効)を外し、センサーが今の一覧に無いルールを1つ足す(有効 2 + 見つからない 1 = 3 つ)。</summary>
    private static void AddMissingRule(AppSettings s, bool dropExamples)
    {
        if (dropExamples)
        {
            s.Alerts.RemoveAll(r => !r.Enabled);
        }
        s.Alerts.Add(new AlertRule
        {
            Enabled = true, Sensor = "/lpc/nct0000/temperature/9", Comparison = Comparison.GreaterOrEqual, Threshold = 60, Clear = 55, SustainSeconds = 30,
        });
    }

    /// <summary>作り物の環境の発報の履歴に、それより前の日の記録を count 件足す(一覧の長さと並びを見るため)。</summary>
    private static void AddFakeHistory(DemoHost host, int count)
    {
        var key = host.Services.Catalog.Resolve(RigSight.Core.Catalog.RoleIds.CpuTemperature) ?? default;
        for (var i = 0; i < count; i++)
        {
            var value = 90 + i % 7 * 0.6;
            host.Services.AlertHistory.Add(new RigSight.Core.Alerts.AlertFiring(Guid.Empty, key, "CPU Package", value, i % 3 != 0, "", "")
            {
                AtUtc = DemoHost.Origin.AddHours(-6 * (i + 1)),
                Comparison = Comparison.GreaterOrEqual,
                Threshold = 90,
                Kind = RigSight.Core.Model.SensorKind.Temperature,
            });
        }
    }

    /// <summary>設定の保存を失敗させる: 一時ファイルの名前にフォルダを置いて書けなくする。</summary>
    private static void BreakSettingsFile(DemoHost host) => Directory.CreateDirectory(host.Services.Paths.SettingsFile + ".tmp");

    private static FrameworkElement DiagnosisOf(DiagCounts counts) =>
        RigSight.App.Pages.Sessions.DiagnosisPanel.Build(new SessionRecord
        {
            Id = Guid.NewGuid(),
            Name = "夜のひと試合",
            StartedAtUtc = DemoHost.Origin,
            EndedAtUtc = DemoHost.Origin.AddSeconds(counts.Samples),
            EndReason = SessionEndReason.Manual,
            Gpu = new SessionGpu("/gpu-nvidia/0", DemoSensorSource.GpuName),
            DiagCounts = counts,
        }, () => { }, _ => { });

    /// <summary>取得 samples 回のうち、各条件に当たった回数。vram が null なら VRAM の総量が取れなかった(分母 0)。</summary>
    private static DiagCounts Counts(long samples, long gpuHigh, long gpuLow, long cpuHigh, long cpuLow, long? vram, long memory, long hot, long battery) =>
        new(samples, new(gpuHigh, samples), new(gpuLow, samples), new(cpuHigh, samples), new(cpuLow, samples),
            vram is { } v ? new(v, samples) : DiagCount.Zero, new(memory, samples), new(hot, samples), new(battery, samples));

    /// <summary>ページの中身と同じ余白・書体で、部品だけを撮る。</summary>
    private static FrameworkElement Framed(FrameworkElement content)
    {
        var host = new Border { Padding = new Thickness(24, 20, 24, 20), Child = content };
        host.SetResourceReference(TextElement.FontFamilyProperty, "Font.Body");
        host.SetResourceReference(TextElement.FontSizeProperty, "Type.Body");
        host.SetResourceReference(TextElement.ForegroundProperty, "Brush.Text");
        return host;
    }

    private static T? PageOf<T>(ShellController shell) where T : class =>
        (shell.Window.FindName("PageHost") as ContentControl)?.Content as T;
}
