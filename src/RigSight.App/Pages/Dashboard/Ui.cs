// ダッシュボードの部品を組むための小さな道具(スタイルとトークンを DynamicResource で付ける・名前を付ける)。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using RigSight.App.Controls;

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

    /// <summary>文字の倍率(Windows の「テキストのサイズ」・ハイコントラスト。SkinManager が Type.Scale に入れる)。</summary>
    public static double TextScale() => Application.Current?.TryFindResource("Type.Scale") is double s ? s : 1.0;

    /// <summary>カードの値の列の幅: スキンの幅に文字の倍率を掛ける(文字を大きくしても値の名前が切れないように)。</summary>
    public static double ValueColumnWidth() =>
        (Application.Current?.TryFindResource("Skin.ValueColumn") is GridLength g && g.IsAbsolute ? g.Value : 190) * TextScale();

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

    /// <summary>カードの題。Heading と同じ書体と大きさで、字間を広げるスキンでは英字の字間を広げる(画面設計書 4.1)。</summary>
    public static SpacedText SpacedHeading(string text)
    {
        var t = new SpacedText { Text = text, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(SpacedText.FontFamilyProperty, text.All(c => c < 128) ? "Font.Number" : "Font.Body");
        t.SetResourceReference(SpacedText.FontSizeProperty, "Type.Heading");
        t.SetResourceReference(SpacedText.ForegroundProperty, "Brush.Text");
        return t;
    }
}
