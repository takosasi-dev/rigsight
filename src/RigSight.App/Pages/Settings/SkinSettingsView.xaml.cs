// スキンの見本の格子と明暗の選択。見本は、そのスキンの辞書(SkinManager.BuildFor)を要素の資源に入れて描いた小さいダッシュボード風の絵(画像にしない)。
// 明暗を選べるのは Fluent とミニマルだけ。ほかは「このスキンはダークのみ」、ハイコントラストは「Windows の配色に従う」。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using RigSight.App.Controls;
using RigSight.App.Themes;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings;

public partial class SkinSettingsView : UserControl
{
    private readonly SettingsContext _c;

    public SkinSettingsView(SettingsContext c)
    {
        _c = c;
        InitializeComponent();
        Fill();
    }

    private void Fill()
    {
        var s = _c.Settings;
        Cards.Children.Clear();
        foreach (var id in Enum.GetValues<SkinId>())
        {
            var name = SkinPalettes.DisplayName(id);
            var card = new RadioButton
            {
                GroupName = "skin",
                Tag = name,
                Content = Preview(id, SettingsValidator.EffectiveMode(id, s.Mode)),
                IsChecked = s.Skin == id,
            };
            card.SetResourceReference(StyleProperty, "SkinCard");
            AutomationProperties.SetAutomationId(card, "Settings.Skin." + id);
            AutomationProperties.SetName(card, name);
            var skin = id;
            card.Checked += (_, _) => Pick(skin);
            Cards.Children.Add(card);
        }
        UpdateMode();
    }

    private void Pick(SkinId id)
    {
        _c.Settings.Skin = id;
        _c.Commit();
        UpdateMode();
    }

    private void UpdateMode()
    {
        var s = _c.Settings;
        var supports = SkinPalettes.SupportsLight(s.Skin);
        var chips = Ui.Chips("Settings.SkinMode", [(SkinMode.Light, "ライト"), (SkinMode.Dark, "ダーク")],
            SettingsValidator.EffectiveMode(s.Skin, s.Mode), mode =>
            {
                _c.Settings.Mode = mode;
                if (_c.Commit())
                {
                    Fill();
                }
            });
        chips.IsEnabled = supports;
        ModeHost.Content = chips;
        ModeNote.Text = supports ? "" : s.Skin == SkinId.HighContrast ? "Windows の配色に従う" : "このスキンはダークのみ";
        ModeNote.Visibility = supports ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>240 x 150 の見本: カード・大きい数字(温度と使用率)・小さい折れ線を、そのスキンの辞書で描く。</summary>
    private static Border Preview(SkinId id, SkinMode mode)
    {
        var root = new Border { Width = 240, Height = 150, ClipToBounds = true, Padding = new Thickness(12) };
        root.Resources.MergedDictionaries.Add(SkinManager.BuildFor(id, mode));
        root.SetResourceReference(Border.BackgroundProperty, "Brush.Bg");
        root.SetResourceReference(Border.CornerRadiusProperty, "Radius.Card");

        var card = new Border { Padding = new Thickness(12, 8, 12, 8) };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.Stroke");
        card.SetResourceReference(Border.BorderThicknessProperty, "Border.Card");
        card.SetResourceReference(Border.CornerRadiusProperty, "Radius.Card");
        root.Child = card;

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        card.Child = grid;

        var title = new TextBlock { Text = "CPU", FontWeight = FontWeights.Bold };
        title.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Body");
        title.SetResourceReference(TextBlock.FontSizeProperty, "Type.Caption");
        title.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        grid.Children.Add(title);

        var numbers = new StackPanel { Orientation = Orientation.Horizontal };
        numbers.Children.Add(Number("65", "°C", "Brush.Temp"));
        var load = Number("42", "%", "Brush.Load");
        load.Margin = new Thickness(16, 0, 0, 0);
        numbers.Children.Add(load);
        Grid.SetRow(numbers, 1);
        grid.Children.Add(numbers);

        var lines = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        var temp = new Sparkline { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        temp.SetData([.. Enumerable.Range(0, 40).Select(i => 55 + i * 0.4 + 1.5 * Math.Sin(i / 3.0))], "Brush.Temp");
        var use = new Sparkline { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Opacity = 0.85 };
        use.SetData([.. Enumerable.Range(0, 40).Select(i => 40 + 12 * Math.Sin(i / 2.1) + 6 * Math.Sin(i / 1.3))], "Brush.Load");
        lines.Children.Add(use);
        lines.Children.Add(temp);
        Grid.SetRow(lines, 2);
        grid.Children.Add(lines);
        return root;
    }

    private static TextBlock Number(string value, string unit, string brushKey)
    {
        var t = new TextBlock();
        t.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Number");
        t.SetResourceReference(TextBlock.FontWeightProperty, "Font.NumberWeight");
        t.SetResourceReference(TextBlock.FontStretchProperty, "Font.NumberStretch");
        Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        var v = new Run(value);
        v.SetResourceReference(TextElement.FontSizeProperty, "Type.Big");
        v.SetResourceReference(TextElement.ForegroundProperty, brushKey);
        var u = new Run(" " + unit);
        u.SetResourceReference(TextElement.FontSizeProperty, "Type.Caption");
        u.SetResourceReference(TextElement.ForegroundProperty, "Brush.Sub");
        t.Inlines.Add(v);
        t.Inlines.Add(u);
        return t;
    }
}
