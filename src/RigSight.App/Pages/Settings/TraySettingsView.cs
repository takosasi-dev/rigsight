// 設定の「トレイと自動起動」: トレイに出す値(FR-34。未選択は CPU の温度の代表センサー)と、ログオン時の自動起動(FR-39)とタスクの状態(E-25)。
// 自動起動はタスクそのものが状態なので settings.json には書かない。作る・消すに失敗したら理由を赤字で出し、スイッチを戻す。
using System.Windows;
using System.Windows.Controls;
using RigSight.Core.Catalog;

namespace RigSight.App.Pages.Settings;

internal sealed class TraySettingsView : ScrollViewer
{
    public TraySettingsView(SettingsContext c, IAutoStart? autoStart)
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };

        var picker = new SensorPicker { MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left, Width = 420 };
        Ui.Id(picker, "Settings.TraySensor");
        picker.Load(c.Services.Catalog, c.Settings.Tray.Sensor ?? RoleIds.CpuTemperature);
        picker.Picked += choice =>
        {
            // CPU の温度の代表センサーは既定(null)として持つ
            c.Settings.Tray.Sensor = choice.Ref == RoleIds.CpuTemperature ? null : choice.Ref;
            c.Commit();
        };
        panel.Children.Add(Ui.Field("トレイに出す値", picker));

        panel.Children.Add(Ui.Field("自動起動", AutoStartBlock(autoStart)));
        Content = panel;
    }

    private static StackPanel AutoStartBlock(IAutoStart? autoStart)
    {
        var box = new StackPanel();
        var status = Ui.Caption("");
        status.Margin = new Thickness(0, 8, 0, 0);
        Ui.Id(status, "Settings.AutoStartStatus");
        var error = Ui.Error();
        Ui.Id(error, "Settings.AutoStartError");

        CheckBox? sw = null;
        sw = Ui.Switch("ログオン時に自動起動", autoStart?.Exists == true, on =>
        {
            if (autoStart is null)
            {
                return;
            }
            var failure = on ? autoStart.Enable() : autoStart.Disable();
            Ui.Show(error, failure);
            sw!.IsChecked = autoStart.Exists;
            ShowStatus();
        }, "Settings.AutoStart");
        sw.IsEnabled = autoStart is not null;
        box.Children.Add(sw);
        box.Children.Add(status);
        box.Children.Add(error);
        ShowStatus();
        return box;

        void ShowStatus()
        {
            status.ClearValue(TextBlock.ForegroundProperty);
            if (autoStart is null)
            {
                status.Text = "この版では使えません";
                return;
            }
            if (!autoStart.Exists)
            {
                status.Text = "タスク: なし";
                return;
            }
            status.Text = "タスク: あり ・ " + (autoStart.RegisteredPath ?? "");
            if (!autoStart.PathMatches)
            {
                status.Text += " ・ パスが違います";
                status.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Warn");
            }
        }
    }
}
