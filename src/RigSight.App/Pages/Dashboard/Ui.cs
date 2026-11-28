// ダッシュボードの部品を組むための小さな道具(スタイルとトークンを DynamicResource で付ける・名前を付ける)。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace RigSight.App.Pages.Dashboard;

internal static class Ui
{
    public static T Styled<T>(this T e, string key) where T : FrameworkElement
    {
        e.SetResourceReference(FrameworkElement.StyleProperty, key);
        return e;
    }

    public static T At<T>(this T e, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement
    {
        e.Margin = new Thickness(left, top, right, bottom);
        return e;
    }

    /// <summary>AutomationId を付け、識別子に使える形なら x:Name と同じ名前(「.」を抜いた形)も付ける。</summary>
    public static T Id<T>(this T e, string automationId) where T : FrameworkElement
    {
        AutomationProperties.SetAutomationId(e, automationId);
        var name = automationId.Replace(".", "", StringComparison.Ordinal);
        if (name.Length > 0 && char.IsLetter(name[0]) && name.All(char.IsLetterOrDigit))
        {
            e.Name = name;
        }
        return e;
    }

    public static TextBlock Text(string text, string style = "Style.Text.Body") =>
        new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }.Styled(style);

    /// <summary>数字の欄(Font.Number・Tabular)。sizeKey は Type.* の名前。</summary>
    public static TextBlock Number(string sizeKey = "Type.Body", string text = "")
    {
        var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }.Styled("Style.Text.Number");
        t.SetResourceReference(TextBlock.FontSizeProperty, sizeKey);
        return t;
    }

    public static Button Button(string text, string? automationId, RoutedEventHandler click, string? style = null)
    {
        var b = new Button { Content = text };
        if (style is not null)
        {
            b.Styled(style);
        }
        if (automationId is not null)
        {
            b.Id(automationId);
        }
        b.Click += click;
        return b;
    }

    /// <summary>区分の名前などの英字の題は Font.Number、日本語を含む題は Font.Body(画面設計書 5.5)。</summary>
    public static TextBlock Heading(string text)
    {
        var t = new TextBlock { Text = text, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.FontFamilyProperty, text.All(c => c < 128) ? "Font.Number" : "Font.Body");
        t.SetResourceReference(TextBlock.FontSizeProperty, "Type.Heading");
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        return t;
    }
}
