// メインウィンドウの枠: 左のナビゲーション、上部の帯、中身(ページ)、下のステータスバー。
// ページは最初に開いたときに作って使い回す。取得の知らせは表示中のページにだけ渡す。
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RigSight.App.Mvvm;
using RigSight.Core.Model;

namespace RigSight.App.Shell;

public sealed record NavEntry(PageId Id, string Title, Geometry Icon)
{
    public string AutomationId => "Nav." + Id;
}

/// <summary>上部の帯の1本。IsNote は「注意」の色、そうでなければ「案内」の色。</summary>
public sealed class BannerItem(string key, string text, bool isNote, string? actionText = null, Action? action = null)
{
    public string Key { get; } = key;
    public string Text { get; } = text;
    public bool IsNote { get; } = isNote;
    public string? ActionText { get; } = actionText;
    public ICommand? Action { get; } = action is null ? null : new RelayCommand(action);
    public Visibility ActionVisibility => Action is null ? Visibility.Collapsed : Visibility.Visible;
}

public partial class MainWindow : Window, INavigator
{
    private readonly Dictionary<PageId, FrameworkElement> _pages = [];
    private readonly Func<PageId, FrameworkElement> _pageFactory;
    private readonly ObservableCollection<BannerItem> _banners = [];
    private IPage? _currentPage;

    /// <param name="pageFactory">ページの ID から中身(IPage を実装した要素)を作る。</param>
    public MainWindow(Func<PageId, FrameworkElement> pageFactory)
    {
        _pageFactory = pageFactory;
        InitializeComponent();
        Banners.ItemsSource = _banners;
        Nav.ItemsSource = Enum.GetValues<PageId>()
            .Select(id => new NavEntry(id, PageInfo.Title(id), (Geometry)FindResource(PageInfo.IconKey(id))))
            .ToList();
        StateChanged += (_, _) => ApplyWindowState();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                _currentPage?.OnHidden();
            }
            else if (_currentPage is not null)
            {
                _currentPage.OnShown(null);
            }
        };
        Current = PageId.Dashboard;
    }

    public PageId Current { get; private set; }

    /// <summary>閉じるボタンが押された。true を返すと閉じずに隠す(閉じたらトレイへ)。</summary>
    public Func<bool>? CloseRequested { get; set; }

    public void Go(PageId page, object? arg = null)
    {
        if (!_pages.TryGetValue(page, out var element))
        {
            element = _pageFactory(page);
            _pages[page] = element;
        }
        if (!ReferenceEquals(PageHost.Content, element))
        {
            _currentPage?.OnHidden();
            PageHost.Content = element;
        }
        Current = page;
        _currentPage = element as IPage;
        if (Nav.SelectedIndex != (int)page)
        {
            Nav.SelectedIndex = (int)page;
        }
        if (IsVisible || arg is not null)
        {
            _currentPage?.OnShown(arg);
        }
    }

    /// <summary>新しい取得(UI スレッド)。表示中のページにだけ渡す。</summary>
    public void OnSample(SampleBatch batch)
    {
        if (IsVisible && WindowState != WindowState.Minimized)
        {
            _currentPage?.OnSample(batch);
        }
    }

    /// <summary>センサーの一覧・別名・代表センサーが変わった。作ってある全ページに伝える。</summary>
    public void OnCatalogChanged()
    {
        foreach (var page in _pages.Values.OfType<IPage>())
        {
            page.OnCatalogChanged();
        }
    }

    /// <summary>上部の帯を出す・差し替える。item が null なら、その鍵の帯を消す。</summary>
    public void SetBanner(string key, BannerItem? item)
    {
        var index = -1;
        for (var i = 0; i < _banners.Count; i++)
        {
            if (_banners[i].Key == key)
            {
                index = i;
                break;
            }
        }
        if (item is null)
        {
            if (index >= 0)
            {
                _banners.RemoveAt(index);
            }
        }
        else if (index >= 0)
        {
            if (_banners[index].Text != item.Text)
            {
                _banners[index] = item;
            }
        }
        else
        {
            _banners.Add(item);
        }
    }

    public void SetStatus(string interval, string lastSample, string log, string health)
    {
        StatusInterval.Text = interval;
        StatusLast.Text = lastSample;
        StatusLog.Text = log;
        StatusHealth.Text = health;
    }

    private void OnNavSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is NavEntry entry && (entry.Id != Current || PageHost.Content is null))
        {
            Go(entry.Id);
        }
    }

    private void ApplyWindowState()
    {
        var maximized = WindowState == WindowState.Maximized;
        // 最大化のとき、ウィンドウは枠の太さの分だけ画面の外にはみ出している
        Frame.Padding = maximized
            ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + SystemParameters.FixedFrameVerticalBorderWidth + 1)
            : new Thickness(0);
        MaximizeIcon.Data = (Geometry)FindResource(maximized ? "Icon.Window.Restore" : "Icon.Window.Maximize");
        MaximizeButton.ToolTip = maximized ? "元に戻す" : "最大化";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "元に戻す" : "最大化");
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (CloseRequested?.Invoke() == true)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
