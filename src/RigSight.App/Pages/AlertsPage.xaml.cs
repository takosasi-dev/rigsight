// アラートのページ(SCR-05): ルールの一覧と状態を出し、右のパネルでルールを足す・直す。有効の切り替えと削除は一覧の行で行う。
// 変更は services.Settings.Alerts を書き換えて Commit。保存に失敗したら赤字で理由を出し、ファイルから読み直して一覧を戻す。
// 新しいルールのしきい値は空欄で始め、無効のまま作る(推測の値を入れない。INV-8)。下に発報の履歴(新しい順。押すと詳細へ)。
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RigSight.App.Mvvm;
using RigSight.App.Pages.Settings;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.Core.Alerts;
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Records;
using RigSight.Core.Settings;

namespace RigSight.App.Pages;

/// <summary>一覧の1行。状態と最後の発報だけが取得のたびに変わる。</summary>
public sealed class AlertRow(Guid ruleId, bool enabled, string sensorName, string condition, string clearText, bool sensorFound) : ObservableObject
{
    private AlertState _state = enabled ? AlertState.Normal : AlertState.Disabled;
    private string _lastFired = ValueFormat.NoValue;

    public Guid RuleId { get; } = ruleId;
    public bool Enabled { get; } = enabled;
    public string SensorName { get; } = sensorName;
    public string Condition { get; } = condition;
    public string ClearText { get; } = clearText;
    /// <summary>センサーが今の一覧に無いルールは薄く出す(画面設計書 7.5)。</summary>
    public double RowOpacity { get; } = sensorFound ? 1.0 : 0.6;
    public string AutomationId => "Alerts.Row." + RuleId.ToString("N");
    public string ToggleName => $"{SensorName} のルールを有効にする";
    public string DeleteName => $"{SensorName} のルールを消す";

    public AlertState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value))
            {
                Raise(nameof(StateText));
            }
        }
    }

    public string StateText => StateName(_state);

    public string LastFired
    {
        get => _lastFired;
        set => Set(ref _lastFired, value);
    }

    public static string StateName(AlertState state) => state switch
    {
        AlertState.Normal => "正常",
        AlertState.Pending => "継続待ち",
        AlertState.Firing => "発報中",
        AlertState.NoValue => "値なし",
        AlertState.SensorMissing => "センサーが見つからない",
        _ => "無効",
    };
}

/// <summary>発報の履歴の1行(画面に出す文字だけを持つ)。</summary>
public sealed record AlertHistoryRow(AlertHistoryEntry Entry, string At, string SensorName, string ValueText, string Condition, string NotifiedText)
{
    public const string Notified = "した";
    public const string NotNotified = "再通知の間隔の内";

    public string Hint => "押すと、このセンサーの詳細のページを開きます";
    public string AccessibleText => $"{At} {SensorName} {ValueText} {Condition} 通知 {NotifiedText}";

    /// <summary>表示名は記録した時の物を出す(別名を後から変えても、発報の時の名前が分かるように)。</summary>
    public static AlertHistoryRow From(AlertHistoryEntry e) => new(e,
        e.AtUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss", Ui.Inv), e.DisplayName, e.ValueText,
        $"{e.ThresholdText} {AlertText.Word(e.Comparison)}", e.Notified ? Notified : NotNotified);
}

public partial class AlertsPage : UserControl, IPage
{
    /// <summary>この幅より狭いと、パネルを一覧の代わりに出す(ウィンドウの幅 1180 px からナビゲーションと余白を引いた値)。</summary>
    private const double NarrowWidth = 910;

    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private readonly ObservableCollection<AlertRow> _rows = [];
    private readonly ObservableCollection<AlertHistoryRow> _history = [];
    private bool _subscribed;
    private bool _editorOpen;
    private Guid? _editingId;
    private Comparison _comparison = Comparison.GreaterOrEqual;
    private int _sustain;
    private int _cooldown;
    private bool _clearTouched;
    private bool _filling;
    private bool _quietSelection;

    public AlertsPage(AppServices services, INavigator navigator)
    {
        _services = services;
        _navigator = navigator;
        InitializeComponent();
        AlertsList.ItemsSource = _rows;
        HistoryList.ItemsSource = _history;
        Picker.Picked += _ => UpdateDraft();
    }

    // ---- IPage ----

    public void OnShown(object? arg)
    {
        if (!_subscribed)
        {
            _services.AlertHistoryChanged += RebuildHistory;
            _subscribed = true;
        }
        Rebuild();
        RebuildHistory();
    }

    public void OnHidden()
    {
        CloseEditor();
        if (_subscribed)
        {
            _services.AlertHistoryChanged -= RebuildHistory;
            _subscribed = false;
        }
    }

    public void OnSample(SampleBatch batch) => UpdateStatuses();

    public void OnCatalogChanged()
    {
        Rebuild();
        if (_editorOpen)
        {
            Picker.Load(_services.Catalog, Picker.SelectedRef);
            UpdateDraft();
        }
    }

    // ---- 一覧 ----

    private void Rebuild()
    {
        var catalog = _services.Catalog;
        var rules = _services.Settings.Alerts;
        _quietSelection = true;
        _rows.Clear();
        foreach (var rule in rules)
        {
            var kind = SensorChoice.KindOf(catalog, rule.Sensor);
            var unit = kind is { } k ? ValueFormat.Unit(k) : "";
            var word = rule.Comparison == Comparison.GreaterOrEqual ? "以上" : "以下";
            _rows.Add(new AlertRow(rule.Id, rule.Enabled,
                SensorChoice.NameOf(catalog, rule.Sensor),
                $"{WithUnit(rule.Threshold, unit)} {word}が {rule.SustainSeconds} 秒",
                WithUnit(rule.Clear, unit),
                catalog.Resolve(rule.Sensor) is not null));
        }
        AlertsList.SelectedItem = _editorOpen ? _rows.FirstOrDefault(r => r.RuleId == _editingId) : null;
        _quietSelection = false;
        UpdateStatuses();

        var empty = rules.Count == 0;
        EmptyState.Visibility = empty && !_editorOpen ? Visibility.Visible : Visibility.Collapsed;
        ListArea.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        var canAdd = SettingsValidator.CanAddRule(rules.Count);
        AlertsAdd.IsEnabled = canAdd;
        // 空のときは中央の「ルールを足す」だけにする
        AlertsAdd.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        LimitText.Visibility = canAdd ? Visibility.Collapsed : Visibility.Visible;
        UpdateLayoutMode();
    }

    private static string WithUnit(double value, string unit) => unit.Length == 0 ? Ui.Plain(value) : $"{Ui.Plain(value)} {unit}";

    private void UpdateStatuses()
    {
        var statuses = _services.Alerts.Statuses.ToDictionary(s => s.RuleId);
        foreach (var row in _rows)
        {
            if (statuses.TryGetValue(row.RuleId, out var st))
            {
                row.State = st.State;
                row.LastFired = st.LastFiredUtc is { } at ? at.ToLocalTime().ToString("MM/dd HH:mm", Ui.Inv) : ValueFormat.NoValue;
            }
        }
    }

    // ---- 発報の履歴 ----

    private void RebuildHistory()
    {
        var entries = _services.AlertHistory.All;
        _history.Clear();
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            _history.Add(AlertHistoryRow.From(entries[i]));
        }
        var empty = entries.Count == 0;
        HistoryList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        HistoryHeader.Visibility = HistoryList.Visibility;
        HistoryEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        HistoryClear.IsEnabled = !empty;
        HistoryCount.Text = empty ? "" : $"{entries.Count} 件(新しい順。{AlertHistory.MaxEntries} 件まで残します)";
    }

    private void OnClearHistory(object sender, RoutedEventArgs e)
    {
        if (_history.Count > 0 && Dialogs.Confirm(Window.GetWindow(this), $"発報の履歴 {_history.Count} 件を消します。消しますか?", "消す"))
        {
            _services.ClearAlertHistory();
        }
    }

    private void OnHistoryRowClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AlertHistoryRow row })
        {
            OpenDetail(row);
        }
    }

    private void OnHistoryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.FocusedElement as FrameworkElement)?.DataContext is AlertHistoryRow row)
        {
            OpenDetail(row);
            e.Handled = true;
        }
    }

    /// <summary>そのセンサーの区分の詳細ページへ移る。センサーが今の一覧に無ければ移らない。</summary>
    private void OpenDetail(AlertHistoryRow row)
    {
        if (_services.Catalog.Find(new SensorKey(row.Entry.Sensor))?.Device is { } device)
        {
            _navigator.Go(PageInfo.ForDevice(device));
        }
    }

    private AlertRule? FindRule(Guid id) => _services.Settings.Alerts.FirstOrDefault(r => r.Id == id);

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AlertRow row })
        {
            ToggleRule(row.RuleId);
        }
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AlertRow row })
        {
            DeleteRule(row.RuleId);
        }
    }

    /// <summary>一覧のキー操作: Space で有効の切り替え、Delete で削除(行の中のスイッチ・ボタンには Tab で止まらないため)。</summary>
    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.FocusedElement as FrameworkElement)?.DataContext is not AlertRow row || Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }
        if (e.Key == Key.Space)
        {
            ToggleRule(row.RuleId);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            DeleteRule(row.RuleId);
            e.Handled = true;
        }
    }

    internal void ToggleRule(Guid id)
    {
        if (FindRule(id) is { } rule)
        {
            rule.Enabled = !rule.Enabled;
            Commit();
            Rebuild();
        }
    }

    internal void DeleteRule(Guid id)
    {
        _services.Settings.Alerts.RemoveAll(r => r.Id == id);
        if (_editingId == id)
        {
            CloseEditor();
        }
        Commit();
        Rebuild();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_quietSelection && AlertsList.SelectedItem is AlertRow row && FindRule(row.RuleId) is { } rule)
        {
            OpenEditor(rule);
        }
    }

    /// <summary>保存して各部品に当てる。失敗したら理由を赤字で出し、ファイルから読み直す。</summary>
    private bool Commit()
    {
        if (_services.Commit())
        {
            Ui.Show(SaveError, null);
            return true;
        }
        Ui.Show(SaveError, $"保存できませんでした({_services.LastSaveError})");
        _services.ReloadSettings();
        return false;
    }

    // ---- パネル ----

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        if (SettingsValidator.CanAddRule(_services.Settings.Alerts.Count))
        {
            OpenEditor(null);
        }
    }

    /// <summary>パネルを開く。rule が null なら新しいルール(しきい値は空欄、継続 10 秒・再通知 300 秒は 9.8 の既定)。</summary>
    internal void OpenEditor(AlertRule? rule)
    {
        var fresh = new AlertRule();
        _editorOpen = true;
        _editingId = rule?.Id;
        _filling = true;
        EditorTitle.Text = rule is null ? "ルールを足す" : "ルールを編集";
        Picker.Load(_services.Catalog, rule?.Sensor);
        SetComparison(rule?.Comparison ?? Comparison.GreaterOrEqual);
        ThresholdBox.Text = rule is null ? "" : Ui.Plain(rule.Threshold);
        ClearBox.Text = rule is null ? "" : Ui.Plain(rule.Clear);
        _sustain = rule?.SustainSeconds ?? fresh.SustainSeconds;
        _cooldown = rule?.CooldownSeconds ?? fresh.CooldownSeconds;
        SustainBox.Text = _sustain.ToString(Ui.Inv);
        CooldownBox.Text = _cooldown.ToString(Ui.Inv);
        // 既にあるルールの解除値は、しきい値を変えても書き換えない
        _clearTouched = rule is not null;
        _filling = false;
        AlertsEditor.Visibility = Visibility.Visible;
        if (rule is null)
        {
            _quietSelection = true;
            AlertsList.SelectedItem = null;
            _quietSelection = false;
        }
        EmptyState.Visibility = Visibility.Collapsed;
        UpdateDraft();
        UpdateLayoutMode();
    }

    internal void OpenEditor(int index)
    {
        if (index >= 0 && index < _services.Settings.Alerts.Count)
        {
            _quietSelection = true;
            AlertsList.SelectedIndex = index;
            _quietSelection = false;
            OpenEditor(_services.Settings.Alerts[index]);
        }
    }

    private void CloseEditor()
    {
        if (!_editorOpen)
        {
            return;
        }
        _editorOpen = false;
        _editingId = null;
        AlertsEditor.Visibility = Visibility.Collapsed;
        _quietSelection = true;
        AlertsList.SelectedItem = null;
        _quietSelection = false;
        EmptyState.Visibility = _services.Settings.Alerts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateLayoutMode();
    }

    private void SetComparison(Comparison comparison)
    {
        _comparison = comparison;
        ComparisonHost.Content = Ui.Chips("Alerts.Editor.Comparison",
            [(Comparison.GreaterOrEqual, "以上"), (Comparison.LessOrEqual, "以下")], comparison, c =>
            {
                _comparison = c;
                UpdateDraft();
            });
    }

    private void OnDraftTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_filling)
        {
            UpdateDraft();
        }
    }

    private void OnClearTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_filling)
        {
            _clearTouched = true;
            UpdateDraft();
        }
    }

    private void OnSecondsLostFocus(object sender, KeyboardFocusChangedEventArgs e) => ReadSeconds();

    /// <summary>継続秒数と再通知の間隔を範囲に寄せる。数でなければ前の値に戻す。</summary>
    private void ReadSeconds()
    {
        _sustain = Ui.TryInt(SustainBox.Text, out var s) ? Math.Clamp(s, 0, 600) : _sustain;
        _cooldown = Ui.TryInt(CooldownBox.Text, out var c) ? Math.Clamp(c, 0, 3600) : _cooldown;
        SustainBox.Text = _sustain.ToString(Ui.Inv);
        CooldownBox.Text = _cooldown.ToString(Ui.Inv);
    }

    /// <summary>入力から、単位・解除値の既定・矛盾の赤字・保存できるかを決め直す。</summary>
    private void UpdateDraft()
    {
        var choice = Picker.Selected;
        var kind = choice?.Kind;
        var unit = kind is { } k ? ValueFormat.Unit(k) : "";
        ThresholdUnit.Text = unit;
        ClearUnit.Text = unit;

        var hasThreshold = Ui.TryNumber(ThresholdBox.Text, out var threshold);
        if (choice is not null && hasThreshold && !_clearTouched)
        {
            _filling = true;
            ClearBox.Text = Ui.Plain(Math.Round(SettingsDefaults.DefaultClear(kind ?? SensorKind.Other, _comparison, threshold), 3));
            _filling = false;
        }
        var hasClear = Ui.TryNumber(ClearBox.Text, out var clear);
        var contradiction = hasThreshold && hasClear && !SettingsValidator.IsClearValid(_comparison, threshold, clear);
        Ui.Show(ClearError, contradiction
            ? _comparison == Comparison.GreaterOrEqual ? "解除値はしきい値より低くしてください" : "解除値はしきい値より高くしてください"
            : null);
        EditorSave.IsEnabled = choice is not null && hasThreshold && hasClear && !contradiction;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        ReadSeconds();
        if (Picker.SelectedRef is not { } sensor || !Ui.TryNumber(ThresholdBox.Text, out var threshold) || !Ui.TryNumber(ClearBox.Text, out var clear))
        {
            return;
        }
        var draft = new AlertRule
        {
            Sensor = sensor,
            Comparison = _comparison,
            Threshold = threshold,
            Clear = clear,
            SustainSeconds = _sustain,
            CooldownSeconds = _cooldown,
        };
        if (!SettingsValidator.IsRuleValid(draft))
        {
            UpdateDraft();
            return;
        }
        var rules = _services.Settings.Alerts;
        var rule = _editingId is { } id ? rules.FirstOrDefault(r => r.Id == id) : null;
        if (rule is null)
        {
            if (!SettingsValidator.CanAddRule(rules.Count))
            {
                return;
            }
            // 新しいルールは無効で作る(9.8 の既定。有効にするのは一覧のスイッチ)
            rule = new AlertRule { Enabled = false };
            rules.Add(rule);
        }
        rule.Sensor = draft.Sensor;
        rule.Comparison = draft.Comparison;
        rule.Threshold = draft.Threshold;
        rule.Clear = draft.Clear;
        rule.SustainSeconds = draft.SustainSeconds;
        rule.CooldownSeconds = draft.CooldownSeconds;
        if (Commit())
        {
            CloseEditor();
        }
        Rebuild();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => CloseEditor();

    // ---- 幅 ----

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => UpdateLayoutMode();

    /// <summary>狭いときは、パネルを開いている間だけ一覧を隠してパネルを全幅に出す(重ならないように)。</summary>
    private void UpdateLayoutMode()
    {
        var narrow = ActualWidth > 0 && ActualWidth < NarrowWidth;
        var hasRules = _services.Settings.Alerts.Count > 0;
        LeftColumn.Visibility = narrow && _editorOpen ? Visibility.Collapsed : Visibility.Visible;
        if (narrow && _editorOpen)
        {
            ListArea.Visibility = Visibility.Collapsed;
            Grid.SetColumn(AlertsEditor, 0);
            AlertsEditor.Width = double.NaN;
            AlertsEditor.Margin = new Thickness(0);
        }
        else
        {
            ListArea.Visibility = hasRules ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumn(AlertsEditor, 1);
            AlertsEditor.Width = 340;
            AlertsEditor.Margin = new Thickness(16, 0, 0, 0);
        }
    }
}
