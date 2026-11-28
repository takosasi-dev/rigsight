// 確認と知らせのダイアログ(画面設計書 DLG-01)。スキンの見た目で出すモーダルの小さいウィンドウ。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RigSight.App.Services;

public static class Dialogs
{
    /// <summary>確認を出す。ok のボタンが押されたら true。Esc と閉じるは「やめる」。</summary>
    public static bool Confirm(Window? owner, string message, string okText, string cancelText = "やめる") =>
        Show(owner, message, okText, cancelText);

    /// <summary>知らせを出す(ボタンは「閉じる」だけ)。</summary>
    public static void Message(Window? owner, string message, string closeText = "閉じる") =>
        Show(owner, message, null, closeText);

    private static bool Show(Window? owner, string message, string? okText, string cancelText)
    {
        owner ??= Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible);
        var result = false;
        var window = new Window
        {
            Title = "RigSight",
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = owner is null,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner is { IsVisible: true } ? owner : null,
            MinWidth = 360,
            MaxWidth = 520,
            UseLayoutRounding = true,
        };
        window.SetResourceReference(Control.BackgroundProperty, "Brush.Surface");
        window.SetResourceReference(Control.ForegroundProperty, "Brush.Text");
        window.SetResourceReference(Control.FontFamilyProperty, "Font.Body");
        window.SetResourceReference(Control.FontSizeProperty, "Type.Body");
        System.Windows.Automation.AutomationProperties.SetAutomationId(window, "Dialog.Confirm");

        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 24, 24, 20) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 0, 24, 20) };
        if (okText is not null)
        {
            var ok = new Button { Content = okText, MinWidth = 88, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
            ok.SetResourceReference(FrameworkElement.StyleProperty, "Style.Button.Primary");
            System.Windows.Automation.AutomationProperties.SetAutomationId(ok, "Dialog.Ok");
            ok.Click += (_, _) =>
            {
                result = true;
                window.Close();
            };
            buttons.Children.Add(ok);
        }
        var cancel = new Button { Content = cancelText, MinWidth = 88, IsCancel = true, IsDefault = okText is null };
        System.Windows.Automation.AutomationProperties.SetAutomationId(cancel, "Dialog.Cancel");
        cancel.Click += (_, _) => window.Close();
        buttons.Children.Add(cancel);

        var panel = new StackPanel();
        panel.Children.Add(text);
        panel.Children.Add(buttons);
        window.Content = panel;
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                window.Close();
            }
        };
        window.ShowDialog();
        return result;
    }
}
