// 設定・アラート・セッションの画面で使う小さな部品(文字・切り替えの組・スイッチ・数の入力欄・欄の並び)をコードで作る。
// 色・文字の大きさ・見た目はスキンのトークンとスタイルの名前を DynamicResource で引き、色の値は書かない。
// 数の入力欄は範囲を見出しに出し、範囲の外は端に寄せ、数でない文字は元の値に戻す(検査の文を増やさない)。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace RigSight.App.Pages.Settings;

internal static class Ui
{
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static TextBlock Text(string text, string style = "Style.Text.Body")
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(FrameworkElement.StyleProperty, style);
        return t;
    }

    public static TextBlock Heading(string text) => Text(text, "Style.Text.Heading");

    public static TextBlock Caption(string text) => Text(text, "Style.Text.Caption");

    /// <summary>入力欄の下の赤い文。最初は隠しておく。</summary>
    public static TextBlock Error()
    {
        var t = Text("", "Style.Text.Error");
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        t.Visibility = Visibility.Collapsed;
        t.Margin = new Thickness(0, 4, 0, 0);
        return t;
    }

    public static void Show(TextBlock error, string? message)
    {
        error.Text = message ?? "";
        error.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    public static T Id<T>(T element, string automationId) where T : DependencyObject
    {
        AutomationProperties.SetAutomationId(element, automationId);
        return element;
    }

    public static T Styled<T>(T element, string styleKey) where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
        return element;
    }

    /// <summary>見出し・中身・説明を縦に並べた欄。欄の間は 20 px。</summary>
    public static StackPanel Field(string label, UIElement control, string? hint = null, TextBlock? error = null)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 20) };
        var head = Text(label);
        head.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(head);
        panel.Children.Add(control);
        // 読み上げで何の欄か分かるよう、見出しを中の最初の入力の部品の名前にする(名前が無い時だけ。ボタン類は自分の文字で読まれる)
        if (Overlay.SettingsUi.FirstControl(control) is { } target and not ContentControl && string.IsNullOrEmpty(AutomationProperties.GetName(target)))
        {
            AutomationProperties.SetName(target, label);
        }
        if (hint is not null)
        {
            var h = Caption(hint);
            h.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(h);
        }
        if (error is not null)
        {
            panel.Children.Add(error);
        }
        return panel;
    }

    /// <summary>横に並べる(間は 8 px)。</summary>
    public static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i] is FrameworkElement fe && i > 0)
            {
                fe.Margin = new Thickness(8, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom);
            }
            if (items[i] is FrameworkElement f)
            {
                f.VerticalAlignment = VerticalAlignment.Center;
            }
            row.Children.Add(items[i]);
        }
        return row;
    }

    /// <summary>切り替えのボタンの組(1つだけ選ぶ)。選んだ値が変わったら onChanged。</summary>
    public static Border Chips<T>(string automationId, IReadOnlyList<(T Value, string Label)> options, T selected, Action<T> onChanged)
    {
        var group = Guid.NewGuid().ToString("N");
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (value, label) in options)
        {
            var chip = new RadioButton
            {
                Content = label,
                GroupName = group,
                IsChecked = EqualityComparer<T>.Default.Equals(value, selected),
                MinWidth = 64,
            };
            chip.SetResourceReference(FrameworkElement.StyleProperty, "Style.Chip");
            AutomationProperties.SetName(chip, label);
            var v = value;
            chip.Checked += (_, _) => onChanged(v);
            panel.Children.Add(chip);
        }
        var border = new Border { Child = panel, HorizontalAlignment = HorizontalAlignment.Left };
        border.SetResourceReference(FrameworkElement.StyleProperty, "Style.ChipGroup");
        AutomationProperties.SetAutomationId(border, automationId);
        return border;
    }

    /// <summary>オン / オフのスイッチ。押されたら onChanged(読み込みで値を入れる間は呼ばない)。</summary>
    public static CheckBox Switch(string label, bool on, Action<bool> onChanged, string automationId)
    {
        var box = new CheckBox { Content = label, IsChecked = on, HorizontalAlignment = HorizontalAlignment.Left };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Style.Switch");
        AutomationProperties.SetAutomationId(box, automationId);
        box.Click += (_, _) => onChanged(box.IsChecked == true);
        return box;
    }

    /// <summary>絞り込みの欄。空の間は「名前で探す」を薄く出す。</summary>
    public static (Grid Host, TextBox Box) SearchBox(string automationId, string name)
    {
        var box = new TextBox();
        AutomationProperties.SetAutomationId(box, automationId);
        AutomationProperties.SetName(box, name);
        var hint = new TextBlock { Text = "名前で探す", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        hint.SetResourceReference(TextBlock.FontSizeProperty, "Type.Table");
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Sub");
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var host = new Grid();
        host.Children.Add(box);
        host.Children.Add(hint);
        return (host, box);
    }

    /// <summary>整数の入力欄。確定(フォーカスが外れる・Enter)で範囲に寄せ、変わっていれば commit。数でなければ元に戻す。</summary>
    public static TextBox IntBox(string automationId, int value, int min, int max, Func<int, bool> commit, double width = 96)
    {
        var last = value;
        var box = NumberField(automationId, value.ToString(Inv), width);
        void Apply()
        {
            if (!TryInt(box.Text, out var v))
            {
                box.Text = last.ToString(Inv);
                return;
            }
            v = Math.Clamp(v, min, max);
            box.Text = v.ToString(Inv);
            if (v != last && commit(v))
            {
                last = v;
            }
        }
        Confirm(box, Apply);
        return box;
    }

    /// <summary>小数の入力欄(空を許す)。空は null。範囲の外は端に寄せ、数でなければ元に戻す。</summary>
    public static TextBox OptionalNumberBox(string automationId, double? value, double min, double max, Func<double?, bool> commit, double width = 120)
    {
        var last = value;
        var box = NumberField(automationId, Plain(value), width);
        void Apply()
        {
            double? v;
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                v = null;
            }
            else if (TryNumber(box.Text, out var d))
            {
                v = Math.Clamp(d, min, max);
            }
            else
            {
                box.Text = Plain(last);
                return;
            }
            box.Text = Plain(v);
            if (v != last && commit(v))
            {
                last = v;
            }
        }
        Confirm(box, Apply);
        return box;
    }

    private static TextBox NumberField(string automationId, string text, double width)
    {
        var box = new TextBox { Text = text, Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(box, automationId);
        Typography.SetNumeralAlignment(box, FontNumeralAlignment.Tabular);
        return box;
    }

    private static void Confirm(TextBox box, Action apply)
    {
        box.LostKeyboardFocus += (_, _) => apply();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                apply();
                box.SelectAll();
                e.Handled = true;
            }
        };
    }

    public static bool TryInt(string text, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, Inv, out value);

    public static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, Inv, out value) && double.IsFinite(value);

    /// <summary>数を、末尾の 0 を付けずに書く(90 → "90"、85.5 → "85.5")。null は空。</summary>
    public static string Plain(double? value) => value is { } v ? v.ToString("0.###", Inv) : "";

    /// <summary>ローカルの日時の短い形(一覧用)。</summary>
    public static string LocalDateTime(DateTime utc) => utc.ToLocalTime().ToString("yyyy/MM/dd HH:mm", Inv);

    /// <summary>長さを h:mm:ss で書く。</summary>
    public static string Duration(TimeSpan span)
    {
        var total = (long)Math.Max(0, Math.Round(span.TotalSeconds));
        return string.Create(Inv, $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}");
    }
}
