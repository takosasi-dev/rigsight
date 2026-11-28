// 設定の「一般」: 閉じたらトレイへ(FR-37)。
using System.Windows.Controls;

namespace RigSight.App.Pages.Settings;

internal sealed class GeneralSettingsView : StackPanel
{
    public GeneralSettingsView(SettingsContext c)
    {
        Children.Add(Ui.Switch("閉じたらトレイへ", c.Settings.CloseToTray, on =>
        {
            c.Settings.CloseToTray = on;
            c.Commit();
        }, "Settings.CloseToTray"));
    }
}
