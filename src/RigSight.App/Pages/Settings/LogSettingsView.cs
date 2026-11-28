// 設定の「取得とログ」: 取得間隔(FR-4)、バッテリーのときの取得間隔(FR-68。バッテリーのある PC だけ)、
// FPS の計測(取得元がある時だけ)。ログの有無・間隔・対象(選んだセンサーのときは絞り込める一覧)・フォルダ(フォルダを選ぶダイアログと既定に戻す)・保存期間(FR-19〜23)。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using RigSight.App.Mvvm;
using RigSight.Core.Format;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings;

/// <summary>「選んだセンサー」の一覧の1行。</summary>
public sealed class LogPick(string key, string title, bool isChecked) : ObservableObject
{
    private bool _isChecked = isChecked;

    public string Key { get; } = key;
    public string Title { get; } = title;

    public bool IsChecked
    {
        get => _isChecked;
        set => Set(ref _isChecked, value);
    }
}

internal sealed class LogSettingsView : ScrollViewer
{
    private readonly SettingsContext _c;
    private readonly FrameworkElement _picks;

    public LogSettingsView(SettingsContext c)
    {
        _c = c;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        var s = c.Settings;
        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };

        IReadOnlyList<(int, string)> intervals = [.. SamplingSettings.Allowed.Select(ms => (ms, $"{ms} ms"))];
        panel.Children.Add(Ui.Field("取得間隔", Ui.Chips("Settings.Interval", intervals, s.Sampling.IntervalMs, ms =>
        {
            _c.Settings.Sampling.IntervalMs = ms;
            _c.Commit();
        })));
        if (c.Services.Power.HasBattery)
        {
            panel.Children.Add(Ui.Field("バッテリーのときの取得間隔", Ui.Chips("Settings.BatteryInterval", intervals, s.Power.BatteryIntervalMs, ms =>
            {
                _c.Settings.Power.BatteryIntervalMs = ms;
                _c.Commit();
            })));
        }

        var logSwitch = Ui.Switch("ログを記録する", s.Log.Enabled, on =>
        {
            _c.Settings.Log.Enabled = on;
            _c.Commit();
        }, "Settings.LogEnabled");
        logSwitch.Margin = new Thickness(0, 4, 0, 20);
        panel.Children.Add(logSwitch);

        panel.Children.Add(Ui.Field("ログの間隔", Ui.Chips("Settings.LogInterval",
            [.. LogSettings.AllowedIntervals.Select(sec => (sec, $"{sec} 秒"))], s.Log.IntervalSeconds, sec =>
            {
                _c.Settings.Log.IntervalSeconds = sec;
                _c.Commit();
            })));

        _picks = BuildPicks();
        var target = new StackPanel();
        target.Children.Add(Ui.Chips("Settings.LogTarget",
            [(LogTarget.Representatives, "代表センサーだけ"), (LogTarget.All, "全センサー"), (LogTarget.Selected, "選んだセンサー")],
            s.Log.Target, t =>
            {
                _c.Settings.Log.Target = t;
                _picks.Visibility = t == LogTarget.Selected ? Visibility.Visible : Visibility.Collapsed;
                _c.Commit();
            }));
        _picks.Visibility = s.Log.Target == LogTarget.Selected ? Visibility.Visible : Visibility.Collapsed;
        target.Children.Add(_picks);
        panel.Children.Add(Ui.Field("ログの対象", target));

        panel.Children.Add(Ui.Field("ログのフォルダ", BuildFolder()));

        panel.Children.Add(Ui.Field("保存期間(日。0 は消さない)",
            Ui.IntBox("Settings.Retention", s.Log.RetentionDays, 0, int.MaxValue, days =>
            {
                _c.Settings.Log.RetentionDays = days;
                return _c.Commit();
            })));
        if (c.Services.Fps is { } fps)
        {
            var heading = Ui.Heading("FPS");
            heading.Margin = new Thickness(0, 8, 0, 12);
            panel.Children.Add(heading);
            panel.Children.Add(new FpsSettingsView(c, fps));
        }
        Content = panel;
    }

    /// <summary>「選んだセンサー」の一覧(絞り込みの欄 + 高さを決めた一覧。チェックを付けるたびに保存)。</summary>
    private StackPanel BuildPicks()
    {
        var catalog = _c.Services.Catalog;
        var selected = _c.Settings.Log.Selected.ToHashSet(StringComparer.Ordinal);
        var items = catalog.Sensors
            .Select(x => new LogPick(x.Key.Identifier,
                $"{catalog.DisplayName(x.Key)}({x.HardwareName} ・ {ValueFormat.KindLabel(x.Kind)})", selected.Contains(x.Key.Identifier)))
            .ToList();
        var view = CollectionViewSource.GetDefaultView(items);

        var (filterHost, filter) = Ui.SearchBox("Settings.LogSelected.Filter", "センサーを名前で探す");
        filterHost.Margin = new Thickness(0, 12, 0, 8);
        filterHost.Width = 360;
        filterHost.HorizontalAlignment = HorizontalAlignment.Left;
        view.Filter = o => filter.Text.Trim().Length == 0 || o is LogPick p && p.Title.Contains(filter.Text.Trim(), StringComparison.OrdinalIgnoreCase);
        filter.TextChanged += (_, _) => view.Refresh();

        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetBinding(ContentControl.ContentProperty, new Binding(nameof(LogPick.Title)));
        check.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(LogPick.IsChecked)) { Mode = BindingMode.TwoWay });
        check.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnPickClick));
        check.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 4));

        var list = new ListBox
        {
            ItemsSource = view,
            Height = 240,
            ItemTemplate = new DataTemplate { VisualTree = check },
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        list.SetResourceReference(StyleProperty, "Style.List");
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "Style.ListRow");
        list.SetResourceReference(BackgroundProperty, "Brush.Surface");
        list.SetResourceReference(ForegroundProperty, "Brush.Text");
        VirtualizingPanel.SetIsVirtualizing(list, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        // Tab は一覧に1回だけ止まるので、フォーカスのある行は Space でチェックを切り替える
        list.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Space && (System.Windows.Input.Keyboard.FocusedElement as FrameworkElement)?.DataContext is LogPick pick)
            {
                pick.IsChecked = !pick.IsChecked;
                SavePick(pick);
                e.Handled = true;
            }
        };
        Ui.Id(list, "Settings.LogSelected");
        System.Windows.Automation.AutomationProperties.SetName(list, "ログに記録するセンサー");

        var box = new StackPanel();
        box.Children.Add(filterHost);
        box.Children.Add(list);
        return box;
    }

    private void OnPickClick(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: LogPick pick })
        {
            SavePick(pick);
        }
    }

    private void SavePick(LogPick pick)
    {
        var list = _c.Settings.Log.Selected;
        list.Remove(pick.Key);
        if (pick.IsChecked)
        {
            list.Add(pick.Key);
        }
        _c.Commit();
    }

    private StackPanel BuildFolder()
    {
        var log = _c.Settings.Log;
        var path = Ui.Text(_c.Services.Paths.LogFolder(log.Folder), "Style.Text.Table");
        path.TextWrapping = TextWrapping.Wrap;
        path.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Mono");
        Ui.Id(path, "Settings.LogFolder");

        var choose = new Button { Content = "フォルダを選ぶ" };
        Ui.Styled(Ui.Id(choose, "Settings.LogFolder.Choose"), "Style.Button.Small");
        var reset = new Button { Content = "既定に戻す", IsEnabled = log.Folder is not null };
        Ui.Styled(Ui.Id(reset, "Settings.LogFolder.Reset"), "Style.Button.Small");
        reset.Click += (_, _) =>
        {
            _c.Settings.Log.Folder = null;
            if (_c.Commit())
            {
                path.Text = _c.Services.Paths.LogFolder(null);
                reset.IsEnabled = false;
            }
        };

        choose.Click += (_, _) => ChooseFolder();

        var box = new StackPanel();
        box.Children.Add(path);
        var buttons = Ui.Row(choose, reset);
        buttons.Margin = new Thickness(0, 8, 0, 0);
        box.Children.Add(buttons);
        return box;

        void ChooseFolder()
        {
            var current = _c.Services.Paths.LogFolder(_c.Settings.Log.Folder);
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "ログのフォルダを選ぶ", Multiselect = false };
            if (Directory.Exists(current))
            {
                dialog.InitialDirectory = current;
            }
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            {
                _c.Settings.Log.Folder = dialog.FolderName;
                if (_c.Commit())
                {
                    path.Text = dialog.FolderName;
                    reset.IsEnabled = true;
                }
            }
        }
    }
}
