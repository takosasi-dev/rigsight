// ダッシュボード(SCR-01)と編集モード(SCR-02)。カードは一覧・スキン・設定が変わった時だけ作り直し、取得のたびには値とグラフだけを書き換える。
// 編集は設定の写しに対して行い、「完了」で設定に入れて保存する。編集中にページを離れたら写しを捨てる(FR-52)。
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Pages.Dashboard;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.App.Themes;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.App.Pages;

public partial class DashboardPage : UserControl, IPage
{
    /// <summary>右の列を横に並べる最小の幅。ウィンドウの幅 1180(画面設計書 6)からナビゲーション 220 と中身の余白 48 を引いた幅。</summary>
    private const double TwoColumnWidth = 1180 - 220 - 48;
    private const double ChartMinWidth = 300, CardPadding = 36, Gap = 16;

    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private readonly Dictionary<string, int> _ranges = [];
    private readonly List<CardView> _views = [];
    private List<DashboardCard>? _draft;
    private string? _selectedId;
    private EditPanel? _panel;

    public DashboardPage(AppServices services, INavigator navigator)
    {
        _services = services;
        _navigator = navigator;
        InitializeComponent();
        services.SettingsChanged += Rebuild;
        services.SessionChanged += UpdateSession;
        Loaded += (_, _) => SkinManager.Changed += OnSkinChanged;
        Unloaded += (_, _) => SkinManager.Changed -= OnSkinChanged;
        Rebuild();
    }

    /// <summary>編集モードの最中か。</summary>
    internal bool Editing => _draft is not null;

    // ---- IPage ----

    public void OnShown(object? arg) => Rebuild();

    public void OnHidden()
    {
        if (_draft is not null)
        {
            // 編集中に離れたら変更を捨てる(FR-52)
            _draft = null;
            _selectedId = null;
            _panel = null;
            Rebuild();
        }
    }

    public void OnSample(SampleBatch batch)
    {
        foreach (var view in _views)
        {
            view.Update(batch);
        }
        UpdateSession();
    }

    public void OnCatalogChanged() => Rebuild(rebuildPanel: true);

    private void OnSkinChanged() => Rebuild(rebuildPanel: true);

    // ---- 組み立て ----

    private List<DashboardCard> Cards => _draft ?? DashboardLogic.CardsOf(_services.Settings);

    private void Rebuild() => Rebuild(rebuildPanel: false);

    private void Rebuild(bool rebuildPanel)
    {
        var editing = Editing;
        DashSessionButton.Visibility = DashEditButton.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        EditReset.Visibility = EditAddCard.Visibility = EditDone.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;

        var statuses = _services.Hub.Statuses;
        var allFailed = DashboardLogic.AllFailed(statuses, out var reason);
        AllFailedPanel.Visibility = allFailed ? Visibility.Visible : Visibility.Collapsed;
        CardsScroll.Visibility = allFailed ? Visibility.Collapsed : Visibility.Visible;
        AllFailedText.Text = DashboardLogic.FailedPrefix + reason;

        var cards = Cards;
        var host = new CardHost
        {
            Services = _services,
            Editing = editing,
            SelectedId = _selectedId,
            Cards = cards,
            Ranges = _ranges,
            Open = card => _navigator.Go(PageInfo.ForDevice(DashboardLogic.DeviceOf(card.Kind) ?? DeviceKind.Cpu)),
            Act = OnCardAction,
        };
        _views.Clear();
        DashLeftColumn.Children.Clear();
        DashRightColumn.Children.Clear();
        if (!allFailed)
        {
            foreach (var card in cards.Where(c => editing || !c.Hidden))
            {
                var view = new CardView(card, host);
                _views.Add(view);
                (DashboardLogic.IsLeft(card) ? DashLeftColumn : DashRightColumn).Children.Add(view.Element);
            }
        }
        PlaceColumns(CardsScroll.ActualWidth);
        UpdatePanel(cards, rebuildPanel);
        var latest = _services.Hub.Latest;
        foreach (var view in _views)
        {
            view.Update(latest);
        }
        UpdateSession();
    }

    private void UpdatePanel(List<DashboardCard> cards, bool rebuild)
    {
        var selected = Editing ? cards.FirstOrDefault(c => c.Id == _selectedId) : null;
        if (selected is null || selected.Kind is CardKind.Processes or CardKind.Energy)
        {
            _panel = null;
            EditPanelContent.Content = null;
            EditPanelHost.Visibility = Visibility.Collapsed;
            return;
        }
        if (rebuild || _panel?.CardId != selected.Id)
        {
            _panel = new EditPanel(_services, selected, () => Rebuild());
            EditPanelContent.Content = _panel.Element;
        }
        else
        {
            _panel.Refresh();
        }
        EditPanelHost.Visibility = Visibility.Visible;
    }

    private void OnCardsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            PlaceColumns(e.NewSize.Width);
        }
    }

    /// <summary>幅が足りれば左右の2列、足りなければ右の列を左の列の下に回す(画面設計書 6)。</summary>
    private void PlaceColumns(double width)
    {
        var both = DashLeftColumn.Children.Count > 0 && DashRightColumn.Children.Count > 0;
        var leftMin = Ui.ValueColumnWidth() + Gap + ChartMinWidth + CardPadding + 4;
        // 文字を大きくしたときは、右の列が潰れないよう、横に並べる幅も同じ倍率で広げる
        var two = both && width >= TwoColumnWidth * Ui.TextScale();
        Grid.SetRow(DashRightColumn, two ? 0 : 1);
        Grid.SetColumn(DashRightColumn, two ? 2 : 0);
        LeftDef.Width = new GridLength(two ? 3 : 1, GridUnitType.Star);
        LeftDef.MinWidth = two ? leftMin : 0;
        GapDef.Width = new GridLength(two ? Gap : 0);
        RightDef.Width = two ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        DashLeftColumn.Visibility = DashLeftColumn.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateSession()
    {
        DashSessionButton.Content = DashboardLogic.SessionButtonText(_services.Sessions.Elapsed);
    }

    // ---- 操作 ----

    private void OnSession(object sender, RoutedEventArgs e)
    {
        _services.ToggleSession();
        UpdateSession();
    }

    private void OnEdit(object sender, RoutedEventArgs e) => EnterEdit();

    private void OnRescan(object sender, RoutedEventArgs e) => _services.Rescan();

    /// <summary>編集モードに入る(設定の写しを作る)。</summary>
    internal void EnterEdit()
    {
        if (_draft is not null)
        {
            return;
        }
        SaveError.Visibility = Visibility.Collapsed;
        _draft = DashboardLogic.Clone(DashboardLogic.CardsOf(_services.Settings));
        _selectedId = null;
        Rebuild();
    }

    /// <summary>編集モードでカードを選ぶ(右のパネルを開く)。</summary>
    internal void SelectCard(string id)
    {
        _selectedId = id;
        Rebuild();
    }

    /// <summary>右のパネルの「値を名前で探す」に文字を入れる(撮影用)。</summary>
    internal void FilterPanel(string text) => _panel?.SetFilter(text);

    private void OnCardAction(DashboardCard card, CardAction action)
    {
        if (_draft is null)
        {
            // 「このカードのセンサーが見つかりません」の「設定」: 編集モードに入ってそのカードを開く
            EnterEdit();
            SelectCard(card.Id);
            return;
        }
        var index = _draft.IndexOf(card);
        if (index < 0)
        {
            return;
        }
        switch (action)
        {
            case CardAction.Select:
                if (_selectedId == card.Id)
                {
                    return;
                }
                _selectedId = card.Id;
                break;
            case CardAction.Up:
            case CardAction.Down:
                DashboardLogic.Move(_draft, index, action == CardAction.Up ? -1 : 1);
                break;
            case CardAction.ToggleHidden:
                card.Hidden = !card.Hidden;
                break;
            case CardAction.Delete:
                if (!DashboardLogic.IsDeletable(card)
                    || !Dialogs.Confirm(Window.GetWindow(this), DashboardLogic.DeleteConfirm(CardView.TitleOf(card)), "消す"))
                {
                    return;
                }
                _draft.RemoveAt(index);
                if (_selectedId == card.Id)
                {
                    _selectedId = null;
                }
                break;
        }
        Rebuild();
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        if (_draft is null || !Dialogs.Confirm(Window.GetWindow(this), DashboardLogic.ResetConfirm, "戻す"))
        {
            return;
        }
        _draft = SettingsDefaults.Cards();
        _selectedId = null;
        Rebuild();
    }

    private void OnAddCard(object sender, RoutedEventArgs e)
    {
        if (_draft is null)
        {
            return;
        }
        if (_draft.Count >= DashboardSettings.MaxCards)
        {
            Dialogs.Message(Window.GetWindow(this), DashboardLogic.TooManyCards);
            return;
        }
        var menu = new ContextMenu { PlacementTarget = EditAddCard, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Item(string text, CardKind kind, string id, bool available = true)
        {
            var item = new MenuItem { Header = text, IsEnabled = available && SettingsValidator.CanAddCard(_draft, kind) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(item, id);
            item.Click += (_, _) => AddCard(kind);
            menu.Items.Add(item);
        }
        Item("自由なカード", CardKind.Custom, "Edit.AddCard.Custom");
        Item("重いプロセス", CardKind.Processes, "Edit.AddCard.Processes", _services.ProcessesAvailable);
        Item("電力量の目安", CardKind.Energy, "Edit.AddCard.Energy");
        menu.IsOpen = true;
    }

    /// <summary>カードを足して選ぶ(撮影からも呼ぶ)。足せなければ false。</summary>
    internal bool AddCard(CardKind kind)
    {
        if (_draft is null || DashboardLogic.NewCard(_draft, kind) is not { } card)
        {
            return false;
        }
        _draft.Add(card);
        _selectedId = card.Id;
        Rebuild();
        return true;
    }

    private void OnDone(object sender, RoutedEventArgs e) => FinishEdit();

    /// <summary>「完了」: 写しを設定に入れて保存する。保存できなければ理由を赤字で出し、設定を読み直す。</summary>
    internal void FinishEdit()
    {
        if (_draft is null)
        {
            return;
        }
        if (_draft.FirstOrDefault(c => !SettingsValidator.IsCardValid(c)) is { } invalid)
        {
            // 操作で範囲外にはならないはずだが、なったら保存せずにそのカードを開いたままにする
            SelectCard(invalid.Id);
            return;
        }
        var cards = _draft;
        _draft = null;
        _selectedId = null;
        _panel = null;
        _services.Settings.Dashboard.Cards = cards;
        if (_services.Commit())
        {
            SaveError.Visibility = Visibility.Collapsed;
        }
        else
        {
            SaveError.Text = _services.LastSaveError;
            SaveError.Visibility = Visibility.Visible;
            _services.ReloadSettings();
        }
        Rebuild();
    }
}
