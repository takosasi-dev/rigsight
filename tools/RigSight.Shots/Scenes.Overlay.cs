// 小窓・オーバーレイ・その設定の場面。窓は表示せず、中身(OverlayView・小窓の中身・設定の部品)だけを撮る。
// オーバーレイは壁紙の色の上(Transparent)に、設定の基準の位置とずれで置く。
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Pages.Settings;
using RigSight.App.Windows;
using RigSight.Core.Catalog;
using RigSight.Core.Settings;
using RigSight.Shots.Demo;

namespace RigSight.Shots;

public static partial class Scenes
{
    static partial void AddOverlay(List<Scene> list)
    {
        list.Add(new("overlay-vertical", 640, 360, "オーバーレイ(既定のプリセット・縦)", () => Overlay(_ => { })) { Transparent = true });
        list.Add(new("overlay-horizontal", 640, 360, "オーバーレイ(横一列・下中央・太い白の縁取り・地 0%)", () => Overlay(p =>
        {
            p.Layout = OverlayLayout.Horizontal;
            p.Position = OverlayPosition.BottomCenter;
            p.Font.Outline = OverlayOutline.Thick;
            p.Font.OutlineColor = OutlineColor.White;
            p.Background.Opacity = 0;
            p.Skin = nameof(SkinId.Gaming);
        })) { Transparent = true, AllSkins = false });
        list.Add(new("overlay-wrap", 360, 130, "オーバーレイ(横一列が折り返して高さに収まらない)", () => Overlay(p =>
        {
            p.Layout = OverlayLayout.Horizontal;
            p.Font.Size = 24;
        })) { Transparent = true, AllSkins = false });
        list.Add(new("overlay-hud", 640, 360, "オーバーレイ(HUD のスキン・地はスキンの色)", () => Overlay(p =>
        {
            p.Skin = nameof(SkinId.Hud);
            p.Font.Size = 20;
            p.Rows[0].Sparkline = true;
            p.Rows[1].Sparkline = true;
        })) { Transparent = true, AllSkins = false });
        list.Add(new("overlay-alert", 640, 360, "オーバーレイ(アラートの行と、プリセットの名前)", () => Overlay(p =>
        {
            p.Rows[0].Sparkline = true;
            p.Colors.UseAlertColors = true;
        }, (host, view) =>
        {
            view.ShowPresetName("ゲーム");
            var key = host.Services.Catalog.Resolve(RoleIds.CpuTemperature) ?? default;
            view.ShowAlert(new RigSight.Core.Alerts.AlertFiring(Guid.Empty, key, "CPU 温度", 91.4, true, "", ""));
        })) { Transparent = true });
        list.Add(new("mini", 320, 360, "小窓(4 つのセンサー)", () => Mini(_ => { })));
        list.Add(new("mini-empty", 320, 160, "小窓(センサーが未選択)", () => Mini(s => s.Mini.Sensors = [])));
        list.Add(new("settings-overlay", 1000, 2300, "設定のオーバーレイの分類", () => SettingsView(h => new OverlaySettingsView(h.Services))));
        list.Add(new("settings-overlay-narrow", 640, 2700, "設定のオーバーレイの分類(狭い幅。プレビューが上)", () => SettingsView(h => new OverlaySettingsView(h.Services))) { AllSkins = false });
        list.Add(new("settings-overlay-duplicated", 1000, 900, "設定のオーバーレイ: 「作業中」を複製した後(上の方だけ)", () => SettingsView(h =>
        {
            var view = new OverlaySettingsView(h.Services);
            h.Services.Settings.Overlay.ActivePreset = 1;
            view.DuplicatePreset();
            return view;
        })));
        list.Add(new("settings-overlay-full", 1000, 520, "設定のオーバーレイ: プリセットが 5 つ(足す・複製は押せない)", () => SettingsView(h =>
        {
            var view = new OverlaySettingsView(h.Services);
            view.DuplicatePreset();
            view.DuplicatePreset();
            view.DuplicatePreset();
            return view;
        })) { AllSkins = false });
        list.Add(new("settings-overlay-page", 1280, 860, "設定のページでオーバーレイの分類を開いた(窓の高さに収まり、項目だけが流れる)", () =>
            HPage(RigSight.App.Shell.PageId.Settings, RigSight.App.Shell.SettingsSection.Overlay)));
        list.Add(new("settings-overlay-page-narrow", 1024, 700, "設定のページのオーバーレイの分類(最小の幅)", () =>
            HPage(RigSight.App.Shell.PageId.Settings, RigSight.App.Shell.SettingsSection.Overlay)) { AllSkins = false });
        list.Add(new("settings-mini", 1000, 760, "設定の小窓の分類", () => SettingsView(h => new MiniSettingsView(h.Services))));
    }

    private static FrameworkElement Overlay(Action<OverlayPreset> configure, Action<DemoHost, OverlayView>? after = null)
    {
        var host = DemoHost.Create(120, s => configure(s.Overlay.Presets[0]));
        var preset = host.Services.Settings.Overlay.Presets[0];
        var view = new OverlayView(host.Services);
        view.SetPreset(preset);
        after?.Invoke(host, view);
        var (h, v) = OverlayWindow.Alignment(preset.Position);
        var center = h == HorizontalAlignment.Center;
        view.HorizontalAlignment = h;
        view.VerticalAlignment = v;
        view.Margin = new Thickness(center ? 0 : preset.OffsetX, preset.OffsetY, center ? 0 : preset.OffsetX, preset.OffsetY);
        return new Grid { Children = { view } };
    }

    private static FrameworkElement Mini(Action<AppSettings> configure)
    {
        var host = DemoHost.Create(120, configure);
        var window = new MiniWindow(host.Services, new MiniController(host.Services));
        window.OnSample(host.Services.Hub.Latest);
        var content = ContentOf(window);
        content.Margin = new Thickness(20);
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.VerticalAlignment = VerticalAlignment.Top;
        return content;
    }

    private static FrameworkElement SettingsView(Func<DemoHost, FrameworkElement> make)
    {
        var host = DemoHost.Create(120, s => s.Overlay.Presets.Add(SecondPreset()));
        var view = make(host);
        view.Margin = new Thickness(24);
        return view;
    }

    private static OverlayPreset SecondPreset()
    {
        var p = SettingsDefaults.Preset();
        p.Name = "作業中";
        p.Rows.RemoveRange(2, 2);
        p.Rows[0].Values.Add(new OverlayValue { Ref = RoleIds.CpuClock, Unit = "GHz", Decimals = 2 });
        return p;
    }
}
