// 小窓とオーバーレイの設定の部品を組む小さな関数(見出し・項目・切り替えの組・つまみ・スイッチ・色の入力)。
// 見た目はスタイルの名前(Style.*)を DynamicResource で引き、色の値は持たない。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using RigSight.App.Services;
using RigSight.Core.Catalog;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings.Overlay;

/// <summary>値の参照の選択肢(役割の ID かセンサーの鍵)。</summary>
public sealed record RefChoice(string Ref, string Text)
{
    public override string ToString() => Text;
}

internal static class SettingsUi
{
    public static TextBlock Text(string text, string style = "Style.Text.Body")
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(FrameworkElement.StyleProperty, style);
        return t;
    }

    public static TextBlock Error()
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        t.SetResourceReference(FrameworkElement.StyleProperty, "Style.Text.Error");
        // スタイルが無い間も赤く出す
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        return t;
    }

    public static void Show(TextBlock error, string? message)
    {
        error.Text = message ?? "";
        error.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>見出しつきの区切り。</summary>
    public static StackPanel Section(Panel parent, string title)
    {
        var heading = Text(title, "Style.Text.Heading");
        heading.FontWeight = FontWeights.Bold;
        heading.Margin = new Thickness(0, parent.Children.Count == 0 ? 0 : 20, 0, 8);
        parent.Children.Add(heading);
        var body = new StackPanel();
        parent.Children.Add(body);
        return body;
    }

    /// <summary>左にラベル、右に操作の1行。</summary>
    public static Grid Field(Panel parent, string label, UIElement control, string? automationId = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var text = Text(label);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn((FrameworkElement)control, 1);
        grid.Children.Add(text);
        grid.Children.Add(control);
        // 名前と ID は、UI オートメーションに出る中の最初の操作の部品に付ける
        if (FirstControl(control) is { } target)
        {
            if (target is not ContentControl && string.IsNullOrEmpty(AutomationProperties.GetName(target)))
            {
                AutomationProperties.SetName(target, label);
            }
            if (automationId is not null)
            {
                AutomationProperties.SetAutomationId(target, automationId);
            }
        }
        parent.Children.Add(grid);
        return grid;
    }

    internal static Control? FirstControl(DependencyObject root)
    {
        if (root is Control c)
        {
            return c;
        }
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (FirstControl(child) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    /// <summary>切り替えのボタンの組(1つだけ押せる)。</summary>
    public static Border Chips<T>(IReadOnlyList<(T Value, string Text)> options, T current, Action<T> changed)
    {
        var group = $"chips-{Guid.NewGuid():N}";
        var panel = new WrapPanel();
        foreach (var (value, text) in options)
        {
            var chip = new RadioButton
            {
                Content = text,
                GroupName = group,
                IsChecked = EqualityComparer<T>.Default.Equals(value, current),
                Margin = new Thickness(0, 0, 4, 0),
                MinHeight = 28,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            chip.SetResourceReference(FrameworkElement.StyleProperty, "Style.Chip");
            chip.Checked += (_, _) => changed(value);
            panel.Children.Add(chip);
        }
        var border = new Border { Child = panel, HorizontalAlignment = HorizontalAlignment.Left };
        border.SetResourceReference(FrameworkElement.StyleProperty, "Style.ChipGroup");
        return border;
    }

    /// <summary>つまみと今の値の文字。値は整数で、変わるたびに changed を呼ぶ。</summary>
    public static Grid Slider(string name, int min, int max, int value, string unit, Action<int> changed)
    {
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            SmallChange = 1,
            LargeChange = Math.Max(1, (max - min) / 10),
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var text = Text(Format(value, unit), "Style.Text.Body");
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(12, 0, 0, 0);
        text.MinWidth = 56;
        slider.ValueChanged += (_, e) =>
        {
            var v = (int)Math.Round(e.NewValue);
            text.Text = Format(v, unit);
            changed(v);
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(text, 1);
        grid.Children.Add(slider);
        grid.Children.Add(text);
        AutomationProperties.SetName(slider, name);
        return grid;
    }

    private static string Format(int value, string unit) => value.ToString(CultureInfo.InvariantCulture) + " " + unit;

    public static CheckBox Switch(string text, bool value, Action<bool> changed)
    {
        var box = new CheckBox { Content = text, IsChecked = value, VerticalContentAlignment = VerticalAlignment.Center };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Style.Switch");
        box.Checked += (_, _) => changed(true);
        box.Unchecked += (_, _) => changed(false);
        return box;
    }

    public static Button Button(string text, Action click, string style = "Style.Button.Small")
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 0, 12, 0), MinHeight = 28, Margin = new Thickness(0, 0, 8, 0) };
        button.SetResourceReference(FrameworkElement.StyleProperty, style);
        button.Click += (_, _) => click();
        return button;
    }

    public static ComboBox Combo<T>(IReadOnlyList<T> items, object? selected, Action<T> changed, double width = double.NaN)
    {
        var combo = new ComboBox { ItemsSource = items, SelectedItem = selected, Width = width, HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 28 };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is T item)
            {
                changed(item);
            }
        };
        return combo;
    }

    /// <summary>
    /// 色の選択: 「スキンの色」か「任意の色」(#RRGGBB の入力)。任意に切り替えたときの初期値は、今のスキンのその色。
    /// </summary>
    public static StackPanel Color(FrameworkElement owner, string? current, string skinColorKey, Action<string?> changed)
    {
        var box = new TextBox { Width = 96, MaxLength = 7, Text = current ?? "", Margin = new Thickness(8, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, "色(#RRGGBB)");
        var error = Error();
        var custom = current is not null;
        box.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        var chips = Chips<bool>([(false, "スキンの色"), (true, "任意の色")], custom, isCustom =>
        {
            custom = isCustom;
            box.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
            if (!isCustom)
            {
                Show(error, null);
                changed(null);
                return;
            }
            if (!IsHex(box.Text))
            {
                box.Text = owner.TryFindResource(skinColorKey) is System.Windows.Media.Color c ? Hex(c) : "";
            }
            if (IsHex(box.Text))
            {
                changed(box.Text.ToUpperInvariant());
            }
        });
        box.TextChanged += (_, _) =>
        {
            if (!custom)
            {
                return;
            }
            if (IsHex(box.Text))
            {
                Show(error, null);
                changed(box.Text.ToUpperInvariant());
            }
            else
            {
                Show(error, "色は #RRGGBB の形で入れてください");
            }
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { chips, box } };
        return new StackPanel { Children = { row, error } };
    }

    public static bool IsHex(string? text) =>
        text is { Length: 7 } && text[0] == '#' && text.Skip(1).All(char.IsAsciiHexDigit);

    private static string Hex(System.Windows.Media.Color c) => string.Create(CultureInfo.InvariantCulture, $"#{c.R:X2}{c.G:X2}{c.B:X2}");

    /// <summary>オーバーレイ・小窓に出せる値の選択肢: 役割(一覧の値を除く)と、全センサー(合成の鍵を除く)。</summary>
    public static List<RefChoice> RefChoices(AppServices services)
    {
        var catalog = services.Catalog;
        var list = new List<RefChoice>();
        foreach (var role in Roles.All)
        {
            if (SettingsValidator.IsValidRef(role.Id, allowList: false) && (!Roles.IsFps(role.Id) || catalog.Resolve(role.Id) is not null))
            {
                list.Add(new RefChoice(role.Id, $"{role.Label}(代表)"));
            }
        }
        foreach (var s in catalog.Sensors)
        {
            if (!s.Key.IsSynthetic)
            {
                list.Add(new RefChoice(s.Key.Identifier,
                    $"{s.HardwareName} / {catalog.DisplayName(s.Key)}({Core.Format.ValueFormat.KindLabel(s.Kind)})"));
            }
        }
        return list;
    }

    /// <summary>選択肢から ref の物を探す。無ければ「見つかりません」の項目を足して返す(設定は消さない)。</summary>
    public static RefChoice Find(List<RefChoice> choices, string valueRef)
    {
        var found = choices.FirstOrDefault(c => c.Ref == valueRef);
        if (found is null)
        {
            found = new RefChoice(valueRef, $"{valueRef}(見つかりません)");
            choices.Add(found);
        }
        return found;
    }

    /// <summary>アイコンだけの小さいボタン(上へ・下へ・消す)。</summary>
    public static Button Icon(string iconKey, string name, Action click)
    {
        var path = new System.Windows.Shapes.Path { Width = 14, Height = 14, Stretch = Stretch.Uniform, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
        path.SetResourceReference(System.Windows.Shapes.Path.DataProperty, iconKey);
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brush.Text");
        var button = new Button { Content = path, Width = 28, Height = 28, ToolTip = name };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Style.Button.Icon");
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }
}
