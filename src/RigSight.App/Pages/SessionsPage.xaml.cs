// セッションと診断のページ(SCR-06): 記録中の帯と経過、保存したセッションの一覧(新しい順)、1つ選ぶと診断、2つ選ぶと比較。
// 診断は保存した計数から Core の Diagnosis で出し直す(FR-85)。3つ目を選んだら、いちばん前に選んだ物を外して2つにする。
// 消すときは確認を出さない(仕様に確認の記載が無い)。消した後は自分で一覧を作り直す(Sessions.Delete は知らせを出さない)。
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RigSight.App.Pages.Sessions;
using RigSight.App.Pages.Settings;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.Core.Model;
using RigSight.Core.Sessions;

namespace RigSight.App.Pages;

public partial class SessionsPage : UserControl, IPage
{
    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private readonly ObservableCollection<SessionRow> _rows = [];
    /// <summary>選んだ順の id(比較は最後の2つ)。</summary>
    private readonly List<Guid> _picked = [];
    private bool _subscribed;
    private bool _quiet;
    private bool _firstShown = true;
    private Guid? _shownActive;

    public SessionsPage(AppServices services, INavigator navigator)
    {
        _services = services;
        _navigator = navigator;
        InitializeComponent();
        SessionList.ItemsSource = _rows;
    }

    // ---- IPage ----

    public void OnShown(object? arg)
    {
        if (!_subscribed)
        {
            _services.SessionChanged += Refresh;
            _subscribed = true;
        }
        Refresh();
        // 初めて開いたときは、いちばん新しいセッションの診断を出しておく
        if (_firstShown && _rows.Count > 0 && _picked.Count == 0)
        {
            Select(_rows[0].Id);
        }
        _firstShown = false;
    }

    public void OnHidden()
    {
        if (_subscribed)
        {
            _services.SessionChanged -= Refresh;
            _subscribed = false;
        }
    }

    public void OnSample(SampleBatch batch)
    {
        if (_services.Sessions.Active?.Id != _shownActive)
        {
            Refresh();
        }
        else
        {
            UpdateBar();
        }
    }

    public void OnCatalogChanged()
    {
    }

    // ---- 一覧 ----

    private void Refresh()
    {
        var sessions = _services.Sessions.Sessions;
        _quiet = true;
        _rows.Clear();
        foreach (var r in sessions.OrderByDescending(s => s.StartedAtUtc))
        {
            _rows.Add(SessionRow.From(r));
        }
        _picked.RemoveAll(id => !sessions.Any(s => s.Id == id));
        foreach (var row in _rows.Where(r => _picked.Contains(r.Id)))
        {
            SessionList.SelectedItems.Add(row);
        }
        _quiet = false;

        var empty = _rows.Count == 0;
        ListArea.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        UpdateBar();
        ShowDetail();
    }

    private void UpdateBar()
    {
        var active = _services.Sessions.Active;
        _shownActive = active?.Id;
        RecordingBand.Visibility = active is null ? Visibility.Collapsed : Visibility.Visible;
        StartButton.Visibility = active is null ? Visibility.Visible : Visibility.Collapsed;
        StartButton.Content = $"セッションを始める({_services.Settings.Hotkeys.SessionToggle})";
        if (active is not null)
        {
            RecordingText.Text = $"記録中「{active.Name}」 {Ui.Duration(_services.Sessions.Elapsed ?? TimeSpan.Zero)}";
        }
    }

    private void OnToggle(object sender, RoutedEventArgs e) => _services.ToggleSession();

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SessionRow row })
        {
            Delete(row.Id);
        }
    }

    /// <summary>一覧のキー操作: Delete でフォーカスのある行を消す(行の中のボタンには Tab で止まらないため)。</summary>
    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None
            && (Keyboard.FocusedElement as FrameworkElement)?.DataContext is SessionRow row)
        {
            Delete(row.Id);
            e.Handled = true;
        }
    }

    private void Delete(Guid id)
    {
        if (_services.Sessions.Delete(id))
        {
            _picked.Remove(id);
            Refresh();
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_quiet)
        {
            return;
        }
        foreach (var row in e.RemovedItems.OfType<SessionRow>())
        {
            _picked.Remove(row.Id);
        }
        foreach (var row in e.AddedItems.OfType<SessionRow>())
        {
            _picked.Remove(row.Id);
            _picked.Add(row.Id);
        }
        if (_picked.Count > 2)
        {
            // 比べられるのは2つ。いちばん前に選んだ物を外す
            _quiet = true;
            while (_picked.Count > 2)
            {
                var drop = _picked[0];
                _picked.RemoveAt(0);
                if (_rows.FirstOrDefault(r => r.Id == drop) is { } row)
                {
                    SessionList.SelectedItems.Remove(row);
                }
            }
            _quiet = false;
        }
        ShowDetail();
    }

    /// <summary>撮影・試験用: このセッションを選ぶ(2つまで)。</summary>
    internal void Select(params Guid[] ids)
    {
        _quiet = true;
        SessionList.SelectedItems.Clear();
        _picked.Clear();
        foreach (var id in ids.Take(2))
        {
            if (_rows.FirstOrDefault(r => r.Id == id) is { } row)
            {
                _picked.Add(id);
                SessionList.SelectedItems.Add(row);
            }
        }
        _quiet = false;
        ShowDetail();
    }

    // ---- 診断・比較 ----

    private void ShowDetail()
    {
        var records = _picked
            .Select(id => _services.Sessions.Sessions.FirstOrDefault(s => s.Id == id))
            .OfType<SessionRecord>()
            .OrderBy(s => s.StartedAtUtc)
            .ToList();
        DetailHost.Content = records.Count switch
        {
            1 => DiagnosisPanel.Build(records[0],
                () => _navigator.Go(PageId.History, new HistoryRequest(records[0].StartedAtUtc, records[0].EndedAtUtc)),
                panel => ImageExport.SaveWithDialog(panel, _services, "診断", Window.GetWindow(this))),
            2 => ComparePanel.Build(records[0], records[1],
                panel => ImageExport.SaveWithDialog(panel, _services, "セッションの比較", Window.GetWindow(this))),
            _ => null,
        };
        DetailScroll.ScrollToTop();
    }
}
