// FPS の計測の場面: GPU のカードの FPS の行があるダッシュボード、FPS の行を足したオーバーレイと小窓、設定の FPS の欄。
// 取得元は作り物(DemoPresentFeed)。本物の ETW は始めない。
using System.Windows;
using RigSight.App.Shell;
using RigSight.App.Windows;
using RigSight.Core.Catalog;
using RigSight.Core.Settings;
using RigSight.Shots.Demo;

namespace RigSight.Shots;

public static partial class Scenes
{
    /// <summary>Program が Scenes.All() の後に足す(Scenes.cs は触らない)。</summary>
    public static void AddFps(List<Scene> list)
    {
        list.Add(new("fps-dashboard", 1280, 860, "FPS: ダッシュボードの GPU のカードに FPS の行(対象のプロセスの名前つき)", () => FpsPage(PageId.Dashboard)));
        list.Add(new("fps-dashboard-tall", 1280, 1200, "FPS: ダッシュボード(縦に長い窓。文字サイズ 150% で FPS の行まで見る)", () => FpsPage(PageId.Dashboard)) { AllSkins = false });
        list.Add(new("fps-dashboard-narrow", 1024, 700, "FPS: ダッシュボード(最小の幅)", () => FpsPage(PageId.Dashboard)) { AllSkins = false });
        list.Add(new("fps-overlay", 640, 360, "FPS: オーバーレイに FPS と下位 1% の行を足した", () => FpsOverlay()) { Transparent = true });
        list.Add(new("fps-mini", 320, 420, "FPS: 小窓に FPS とフレーム時間を足した", () => FpsMini()));
        list.Add(new("fps-settings", 1280, 1100, "FPS: 設定の取得とログの分類(FPS の欄。測っている)", () => FpsPage(PageId.Settings, SettingsSection.SamplingAndLog)) { AllSkins = false });
        list.Add(new("fps-settings-off", 1280, 1100, "FPS: 設定の FPS の欄(オフ。対象にしない名前が 2 つ)", () => FpsPage(PageId.Settings, SettingsSection.SamplingAndLog,
            s =>
            {
                s.Fps.Enabled = false;
                s.Fps.ExcludedProcesses = ["launcher.exe", "browser.exe"];
            })) { AllSkins = false });
        list.Add(new("fps-sessions", 1280, 860, "FPS: セッションの診断の欄に FPS の対象", () => FpsPage(PageId.Sessions, seconds: 600)) { AllSkins = false });
        list.Add(new("fps-sessions-compare", 1280, 1000, "FPS: セッションの比較の表に FPS と下位 1%", () => FpsPage(PageId.Sessions, seconds: 600, after: (host, shell) =>
        {
            host.Services.Sessions.Stop(RigSight.Core.Sessions.SessionEndReason.Manual);
            var page = PageOf<RigSight.App.Pages.SessionsPage>(shell);
            page?.OnShown(null);
            page?.Select([.. host.Services.Sessions.Sessions.Select(x => x.Id)]);
        })) { AllSkins = false });
        list.Add(new("fps-settings-unavailable", 1280, 1100, "FPS: 設定の FPS の欄(測れない。理由の1行)", () => FpsPage(PageId.Settings, SettingsSection.SamplingAndLog,
            unavailable: true)) { AllSkins = false });
    }

    private static FrameworkElement FpsPage(PageId page, object? arg = null, Action<AppSettings>? configure = null, bool unavailable = false,
        int seconds = 120, Action<DemoHost, ShellController>? after = null)
    {
        var skin = RigSight.App.Themes.SkinManager.Current;
        var host = DemoHost.Create(seconds, s =>
        {
            s.Skin = skin.Id;
            s.Mode = skin.Mode;
            configure?.Invoke(s);
        }, fps: true, fpsUnavailable: unavailable);
        var shell = host.Shell(page, arg);
        after?.Invoke(host, shell);
        return ContentOf(shell.Window);
    }

    private static FrameworkElement FpsOverlay()
    {
        var host = DemoHost.Create(120, s => s.Overlay.Presets[0].Rows.Add(new OverlayRow
        {
            Label = "FPS",
            Values =
            [
                new OverlayValue { Ref = RoleIds.FpsCurrent, Decimals = 0 },
                new OverlayValue { Ref = RoleIds.FpsLow1, Decimals = 0 },
            ],
        }), fps: true);
        var preset = host.Services.Settings.Overlay.Presets[0];
        var view = new OverlayView(host.Services);
        view.SetPreset(preset);
        var (h, v) = OverlayWindow.Alignment(preset.Position);
        var center = h == HorizontalAlignment.Center;
        view.HorizontalAlignment = h;
        view.VerticalAlignment = v;
        view.Margin = new Thickness(center ? 0 : preset.OffsetX, preset.OffsetY, center ? 0 : preset.OffsetX, preset.OffsetY);
        return new System.Windows.Controls.Grid { Children = { view } };
    }

    private static FrameworkElement FpsMini()
    {
        var host = DemoHost.Create(120, s => s.Mini.Sensors.AddRange([RoleIds.FpsCurrent, RoleIds.FpsFrameTime]), fps: true);
        var window = new MiniWindow(host.Services, new MiniController(host.Services));
        window.OnSample(host.Services.Hub.Latest);
        var content = ContentOf(window);
        content.Margin = new Thickness(20);
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.VerticalAlignment = VerticalAlignment.Top;
        return content;
    }
}
