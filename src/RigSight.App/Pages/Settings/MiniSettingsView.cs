// 設定のページの「小窓」の分類の中身(仕様書 FR-40、画面設計書 7.7)。出すセンサー(1〜8 個)・最前面・不透明度。
// 変更は操作のたびに保存する。自分の保存で来た設定の知らせでは組み直さない(フォーカスを飛ばさない)。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using RigSight.App.Pages.Settings.Overlay;
using RigSight.App.Services;
using RigSight.App.Windows;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings;

public sealed class MiniSettingsView : UserControl
{
    private readonly AppServices _services;
    // 右の 8 は流れる時のスクロールバーの分
    private readonly StackPanel _root = new() { MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _error = SettingsUi.Error();
    private readonly System.Windows.Threading.DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private bool _committing;

    public MiniSettingsView(AppServices services)
    {
        _services = services;
        AutomationProperties.SetAutomationId(this, "Settings.Mini");
        // センサーが 8 個で文字が大きいと窓の高さに収まらないので、ほかの分類と同じく中身を流す
        Content = new ScrollViewer
        {
            Content = _root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        _saveSoon.Tick += (_, _) => Save(rebuild: false);
        Build();
        Loaded += (_, _) =>
        {
            // 外れている間に設定が替わっていることがある(小窓のメニュー・読み直し)
            Build();
            _services.SettingsChanged += OnSettingsChanged;
            _services.CatalogChanged += OnSettingsChanged;
        };
        Unloaded += (_, _) =>
        {
            if (_saveSoon.IsEnabled)
            {
                Save(rebuild: false);
            }
            _services.SettingsChanged -= OnSettingsChanged;
            _services.CatalogChanged -= OnSettingsChanged;
        };
    }

    private void OnSettingsChanged()
    {
        if (!_committing)
        {
            Build();
        }
    }

    private void Build()
    {
        _root.Children.Clear();
        var mini = _services.Settings.Mini;
        var catalog = _services.Catalog;

        var sensors = SettingsUi.Section(_root, "出すセンサー");
        sensors.Children.Add(SettingsUi.Text($"1〜{SettingsValidator.MaxMiniSensors} 個。上から順に小窓に並びます。", "Style.Text.Caption"));
        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
        AutomationProperties.SetAutomationId(list, "Settings.Mini.Sensors");
        for (var i = 0; i < mini.Sensors.Count; i++)
        {
            var index = i;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var name = RefText.DisplayName(catalog, mini.Sensors[i]);
            var up = SettingsUi.Icon("Icon.Up", $"{name} を上へ", () => Move(index, -1));
            up.IsEnabled = i > 0;
            var down = SettingsUi.Icon("Icon.Down", $"{name} を下へ", () => Move(index, 1));
            down.IsEnabled = i < mini.Sensors.Count - 1;
            var remove = SettingsUi.Icon("Icon.Trash", $"{name} を消す", () => Remove(index));
            buttons.Children.Add(up);
            buttons.Children.Add(down);
            buttons.Children.Add(remove);
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            var text = SettingsUi.Text($"{i + 1}. {name}");
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            list.Children.Add(row);
        }
        if (mini.Sensors.Count == 0)
        {
            list.Children.Add(SettingsUi.Text("まだ選んでいません", "Style.Text.Caption"));
        }
        sensors.Children.Add(list);

        if (mini.Sensors.Count < SettingsValidator.MaxMiniSensors)
        {
            var choices = SettingsUi.RefChoices(_services).Where(c => !mini.Sensors.Contains(c.Ref)).ToList();
            var combo = new ComboBox { ItemsSource = choices, MinWidth = 320, MinHeight = 28, Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetName(combo, "足すセンサー");
            AutomationProperties.SetAutomationId(combo, "Settings.Mini.AddChoice");
            var add = SettingsUi.Button("足す", () =>
            {
                if (combo.SelectedItem is RefChoice c)
                {
                    mini.Sensors.Add(c.Ref);
                    Save(rebuild: true);
                }
            });
            AutomationProperties.SetAutomationId(add, "Settings.Mini.Add");
            sensors.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { combo, add } });
        }

        var look = SettingsUi.Section(_root, "表示");
        var topmost = SettingsUi.Switch("最前面に出す", mini.Topmost, on =>
        {
            mini.Topmost = on;
            Save(rebuild: false);
        });
        AutomationProperties.SetAutomationId(topmost, "Settings.Mini.Topmost");
        look.Children.Add(topmost);
        SettingsUi.Field(look, "不透明度", SettingsUi.Slider("不透明度", 50, 100, (int)Math.Round(mini.Opacity * 100), "%", v =>
        {
            mini.Opacity = v / 100.0;
            // つまみを動かしている間は保存をまとめる
            _saveSoon.Stop();
            _saveSoon.Start();
        }), "Settings.Mini.Opacity");
        _root.Children.Add(_error);
    }

    private void Move(int index, int delta)
    {
        var list = _services.Settings.Mini.Sensors;
        var to = index + delta;
        if (to < 0 || to >= list.Count)
        {
            return;
        }
        (list[index], list[to]) = (list[to], list[index]);
        Save(rebuild: true);
    }

    private void Remove(int index)
    {
        _services.Settings.Mini.Sensors.RemoveAt(index);
        Save(rebuild: true);
    }

    private void Save(bool rebuild)
    {
        _saveSoon.Stop();
        _committing = true;
        bool ok;
        try
        {
            ok = _services.Commit();
        }
        finally
        {
            _committing = false;
        }
        if (!ok)
        {
            var message = _services.LastSaveError;
            _services.ReloadSettings();
            Build();
            SettingsUi.Show(_error, message);
            return;
        }
        SettingsUi.Show(_error, null);
        if (rebuild)
        {
            Build();
        }
    }
}
