// README に載せる画像のための場面。小窓とオーバーレイを、壁紙に見立てた地の上に並べる(ゲームの画面は使わない)。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RigSight.App.Shell;
using RigSight.App.Windows;
using RigSight.Shots.Demo;

namespace RigSight.Shots;

public static partial class Scenes
{
    private static void AddReadme(List<Scene> list)
    {
        list.Add(new("topology", 1280, 860, "構成図(マザーボードを頂点にした組織図)", () => Page(PageId.Topology)));
        list.Add(new("topology-narrow", 1024, 700, "構成図(最小の大きさ)", () => Page(PageId.Topology)) { AllSkins = false });
        list.Add(new("topology-laptop", 1280, 860, "構成図(マザーボードのセンサーが無い PC)", () => Page(PageId.Topology, withMotherboard: false)) { AllSkins = false });
        list.Add(new("readme-mini-overlay", 960, 540, "README 用: 小窓とオーバーレイ(壁紙に見立てた地の上)", MiniAndOverlay) { Transparent = true, AllSkins = false });
    }

    private static FrameworkElement MiniAndOverlay()
    {
        var host = DemoHost.Create(600, s =>
        {
            var preset = s.Overlay.Presets[0];
            preset.Font.Size = 18;
            preset.Rows[0].Sparkline = true;
            preset.Rows[1].Sparkline = true;
        });
        Brush Res(string key) => (Brush)Application.Current.Resources[key];

        var root = new Grid();
        // 壁紙に見立てた絵: 地面・窓・日の丸い光
        root.Children.Add(new Rectangle { Fill = Res("Brush.Preview.Ground"), Height = 150, VerticalAlignment = VerticalAlignment.Bottom });
        root.Children.Add(new Ellipse { Fill = Res("Brush.Preview.Accent"), Width = 84, Height = 84, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 60, 330, 0), Opacity = 0.9 });
        root.Children.Add(new Border
        {
            Background = Res("Brush.Preview.Window"), CornerRadius = new CornerRadius(8), Width = 360, Height = 230, Opacity = 0.92,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(200, 0, 0, 70),
        });

        var overlay = new OverlayView(host.Services) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16) };
        overlay.SetPreset(host.Services.Settings.Overlay.Presets[0]);
        root.Children.Add(overlay);

        var window = new MiniWindow(host.Services, new MiniController(host.Services));
        window.OnSample(host.Services.Hub.Latest);
        var mini = ContentOf(window);
        mini.HorizontalAlignment = HorizontalAlignment.Right;
        mini.VerticalAlignment = VerticalAlignment.Bottom;
        mini.Margin = new Thickness(0, 0, 40, 60);
        root.Children.Add(mini);
        return root;
    }
}
