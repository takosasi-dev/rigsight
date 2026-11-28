// 履歴のページ(SCR-04): CSV のログを範囲で読み、折れ線(8 本まで)か散布図で出す。目印・セッションの開始と終了を縦線で重ねる。
// 読み込みは裏のスレッドで行い、範囲や選択を変えたら前の読み込みを取り消す。結果は Dispatcher で画面のスレッドに戻す。
// 読み込みと描画の所要時間を applog に書く(NFR-5)。時刻は IClock だけを使う。
// グラフの下に範囲の統計の表(凡例を兼ね、押すと線を隠す)。グラフのドラッグで拡大し、「前の範囲に戻る」で戻す。
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RigSight.App.Controls;
using RigSight.App.Pages.Detail;
using RigSight.App.Pages.History;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Log;
using RigSight.Core.Model;
using RigSight.Core.Records;

namespace RigSight.App.Pages;

public partial class HistoryPage : UserControl, IPage
{
    private const string NoLogText = "この範囲のログはありません";
    private const string RangeTooLongText = "範囲は 7 日までです";
    private const string NotLoggedText = "この値はログに記録されていません。";
    private const string NoCommonRowsText = "選んだ2つの値が同じ時刻に記録されていません";

    private sealed record Outcome(int Version, DateTime FromUtc, DateTime ToUtc, IReadOnlyList<LogColumn> Columns,
        HistoryResult? Lines, IReadOnlyList<SeriesStats?> Stats, ScatterResult? Scatter, long ReadMs);

    /// <summary>目印の一覧から拡大するときの、目印の前後の長さ。</summary>
    private static readonly TimeSpan MarkerZoomHalf = TimeSpan.FromMinutes(5);

    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private readonly List<SensorKey> _selected = [];
    private readonly ObservableCollection<MarkerRow> _markerRows = [];
    private IReadOnlyList<LogColumn> _columns = [];
    private IReadOnlyList<SeriesInput> _inputs = [];
    private IReadOnlyList<SensorKey> _keys = [];          // _inputs と同じ順
    private IReadOnlyList<SeriesStats?> _stats = [];      // _inputs と同じ順(間引く前の値から)
    private readonly HashSet<SensorKey> _hidden = [];     // 凡例で一時的に隠した線
    private readonly RangeHistory _back = new();
    private (DateTime From, DateTime To)? _exact;         // 拡大で決めた任意の範囲(入力欄は 5 分刻みなので別に持つ)
    private DateTime _from;
    private DateTime _to;
    private bool _ready;
    private bool _selectionChosen;
    private bool _updatingChoices;
    private bool _scatter;
    private SensorKey? _x;
    private SensorKey? _y;
    private CancellationTokenSource? _cts;
    private Task<Outcome>? _pending;
    private int _version;
    private bool _applied = true;
    private bool _visible;
    private string _choiceStamp = "";

    public HistoryPage(AppServices services, INavigator navigator)
    {
        _services = services;
        _navigator = navigator;
        InitializeComponent();
        MarkerList.ItemsSource = _markerRows;
        for (var h = 0; h < 24; h++)
        {
            FromHour.Items.Add(h.ToString("00", CultureInfo.InvariantCulture));
            ToHour.Items.Add(h.ToString("00", CultureInfo.InvariantCulture));
        }
        for (var m = 0; m < 60; m += 5)
        {
            FromMinute.Items.Add(m.ToString("00", CultureInfo.InvariantCulture));
            ToMinute.Items.Add(m.ToString("00", CultureInfo.InvariantCulture));
        }
        services.MarkersChanged += RefreshMarkers;
        services.SessionChanged += RefreshMarkers;
        Chart.RangeSelected += Zoom;
        Chart.KeyDown += OnChartKeyDown;
        Chart.IsKeyboardFocusedChanged += (_, _) => KeyHint.Visibility = Chart.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
        _ready = true;
    }

    // ---- IPage ----

    public void OnShown(object? arg)
    {
        if (arg is HistoryRequest request)
        {
            // セッションの範囲は秒まで正確に読む(入力欄には 5 分刻みで出す)
            SetCustom(request.FromUtc, request.ToUtc);
            _exact = (request.FromUtc, request.ToUtc);
            _back.Clear();
            UpdateBack();
        }
        _visible = true;
        // 「直近」の範囲は開くたびに今から数え直す
        Load();
    }

    public void OnHidden() => _visible = false;

    public void OnSample(SampleBatch batch)
    {
    }

    public void OnCatalogChanged()
    {
        // 表示名(別名)を引き直す。読み直しはしない
        if (_visible && !_selectionChosen)
        {
            Load(); // センサーを開き終えた: 最初の選択を入れて読む
        }
        else if (_applied && _ready)
        {
            RebuildChoices();
        }
    }

    // ---- 撮影・試験用 ----

    /// <summary>グラフに出す値を決めて読み直す(値の参照: 役割の ID かセンサーの鍵)。</summary>
    internal void SelectForShots(IEnumerable<string> valueRefs)
    {
        _selectionChosen = true;
        _selected.Clear();
        _selected.AddRange(valueRefs.Select(r => _services.Catalog.Resolve(r)).OfType<SensorKey>().Distinct());
        Load();
    }

    /// <summary>散布図にして X と Y を決める。</summary>
    internal void ScatterForShots(string xRef, string yRef)
    {
        _x = _services.Catalog.Resolve(xRef);
        _y = _services.Catalog.Resolve(yRef);
        ModeScatter.IsChecked = true;
    }

    /// <summary>グラフのドラッグと同じ道で範囲を拡大する。</summary>
    internal void ZoomForShots(DateTime fromUtc, DateTime toUtc) => Zoom(fromUtc, toUtc);

    /// <summary>グラフにフォーカスがある時と同じ案内を出す(窓なしの撮影ではフォーカスを取れない)。</summary>
    internal void ShowKeyHintForShots() => KeyHint.Visibility = Visibility.Visible;

    /// <summary>ドラッグの途中(範囲の帯)を描かせる。</summary>
    internal void SelectingForShots(DateTime fromUtc, DateTime toUtc) => Chart.PreviewSelection(fromUtc, toUtc);

    /// <summary>統計の表の行を押したのと同じ道で線を隠す。</summary>
    internal void HideForShots(string valueRef)
    {
        if (_services.Catalog.Resolve(valueRef) is { } key)
        {
            ToggleHidden(key);
        }
    }

    /// <summary>今の読み込みが終わるまで待ち、結果を画面に当てる(撮影用。裏のスレッドは画面のスレッドを待たない)。</summary>
    internal void WaitForLoad()
    {
        if (_pending is not { } task)
        {
            return;
        }
        try
        {
            task.Wait();
        }
        catch (AggregateException)
        {
            // 取り消し・失敗は Complete が見て出す
        }
        Complete(task);
    }

    // ---- 範囲 ----

    private void OnRangeChecked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _updatingChoices)
        {
            return;
        }
        // 利用者が範囲を選び直した: 拡大の範囲と戻る先を捨てる
        _exact = null;
        _back.Clear();
        UpdateBack();
        var custom = RangeCustom.IsChecked == true;
        CustomPanel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        if (custom && FromDate.SelectedDate is null)
        {
            var now = _services.Clock.UtcNow;
            SetCustom(now.AddHours(-1), now);
        }
        Load();
    }

    private void OnCustomChanged(object sender, RoutedEventArgs e)
    {
        if (_ready && RangeCustom.IsChecked == true && !_updatingChoices)
        {
            _exact = null;
            _back.Clear();
            UpdateBack();
            Load();
        }
    }

    /// <summary>グラフのドラッグ・目印の一覧から: 今の範囲を覚えてから、選んだ範囲を「任意」にして読み直す。</summary>
    private void Zoom(DateTime fromUtc, DateTime toUtc)
    {
        if (_to <= _from)
        {
            return; // まだ何も読んでいない
        }
        _back.Push(new RangeState(CurrentChoice(), _from, _to));
        var (from, to) = RangeHistory.Widen(fromUtc, toUtc, RangeHistory.MinSpan);
        ApplyRange(new RangeState(RangeChoice.Custom, from, to));
    }

    /// <summary>グラフにフォーカスがある時のキー: 左右で動かし、+ と - で拡大と縮小、Esc で前の範囲に戻る(ドラッグの途中の Esc はグラフが先に取る)。</summary>
    // 日本語入力がオンの時は、+ と - が ImeProcessed で届くので元のキーを見る
    private void OnChartKeyDown(object sender, KeyEventArgs e) => e.Handled = ChartKey(e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key);

    /// <summary>キーを1つ処理する。受け取った(ほかへ回さない)なら true。撮影からも同じ道で呼ぶ。</summary>
    internal bool ChartKey(Key key)
    {
        if (key == Key.Escape)
        {
            if (_back.Pop() is not { } state)
            {
                return false;
            }
            ApplyRange(state);
            return true;
        }
        var action = ChartKeys.ActionOf(key);
        if (action == ChartKeyAction.None || _scatter || Chart.IsSelectingRange)
        {
            return false;
        }
        // 端で動けないときも受け取る(左右でフォーカスが隣へ移らないように)。
        // 読み込みの途中は、まだ古い範囲を持っているので動かさない(押しっぱなしで同じ範囲を「前の範囲」に積み続けない)
        if (_applied && _to > _from && ChartKeys.Next(action, _from, _to, _services.Clock.UtcNow, HistoryReader.MaxRange) is { } next)
        {
            Zoom(next.FromUtc, next.ToUtc);
        }
        return true;
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (_back.Pop() is { } state)
        {
            ApplyRange(state);
        }
    }

    private RangeChoice CurrentChoice() =>
        RangeCustom.IsChecked == true ? RangeChoice.Custom
        : RangeHour6.IsChecked == true ? RangeChoice.Hour6
        : RangeHour24.IsChecked == true ? RangeChoice.Hour24
        : RangeDay7.IsChecked == true ? RangeChoice.Day7
        : RangeChoice.Hour1;

    /// <summary>範囲の選び方を画面に当てて読み直す。「直近」は今から数え直し、任意は覚えた範囲を秒まで使う。</summary>
    private void ApplyRange(RangeState state)
    {
        _updatingChoices = true;
        try
        {
            var chip = state.Choice switch
            {
                RangeChoice.Hour6 => RangeHour6,
                RangeChoice.Hour24 => RangeHour24,
                RangeChoice.Day7 => RangeDay7,
                RangeChoice.Custom => RangeCustom,
                _ => RangeHour1,
            };
            chip.IsChecked = true;
        }
        finally
        {
            _updatingChoices = false;
        }
        if (state.Choice == RangeChoice.Custom)
        {
            SetCustom(state.FromUtc, state.ToUtc);
            _exact = (state.FromUtc, state.ToUtc);
        }
        else
        {
            _exact = null;
            CustomPanel.Visibility = Visibility.Collapsed;
        }
        UpdateBack();
        Load();
    }

    private void UpdateBack() => BackButton.Visibility = _back.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>任意の範囲の入力に入れる(分は 5 分刻みで、開始は切り捨て・終了は切り上げ)。</summary>
    private void SetCustom(DateTime fromUtc, DateTime toUtc)
    {
        _updatingChoices = true;
        try
        {
            var from = fromUtc.ToLocalTime();
            var to = toUtc.ToLocalTime();
            from = from.Date.AddHours(from.Hour).AddMinutes(from.Minute / 5 * 5);
            to = to.Date.AddHours(to.Hour).AddMinutes((to.Minute + 4) / 5 * 5);
            FromDate.SelectedDate = from.Date;
            FromHour.SelectedIndex = from.Hour;
            FromMinute.SelectedIndex = from.Minute / 5;
            ToDate.SelectedDate = to.Date;
            ToHour.SelectedIndex = to.Hour;
            ToMinute.SelectedIndex = to.Minute / 5;
            RangeCustom.IsChecked = true;
            CustomPanel.Visibility = Visibility.Visible;
        }
        finally
        {
            _updatingChoices = false;
        }
    }

    /// <summary>今の範囲(UTC)。任意の範囲の入力が足りなければ null。</summary>
    private (DateTime From, DateTime To)? CurrentRange()
    {
        var now = _services.Clock.UtcNow;
        if (RangeCustom.IsChecked != true)
        {
            var span = RangeHour6.IsChecked == true ? TimeSpan.FromHours(6)
                : RangeHour24.IsChecked == true ? TimeSpan.FromHours(24)
                : RangeDay7.IsChecked == true ? TimeSpan.FromDays(7)
                : TimeSpan.FromHours(1);
            return (now - span, now);
        }
        if (_exact is { } exact)
        {
            return exact;
        }
        if (FromDate.SelectedDate is not { } fd || ToDate.SelectedDate is not { } td
            || FromHour.SelectedIndex < 0 || FromMinute.SelectedIndex < 0 || ToHour.SelectedIndex < 0 || ToMinute.SelectedIndex < 0)
        {
            return null;
        }
        static DateTime Utc(DateTime date, int hour, int minuteIndex) =>
            DateTime.SpecifyKind(date.Date.AddHours(hour).AddMinutes(minuteIndex * 5), DateTimeKind.Local).ToUniversalTime();
        return (Utc(fd, FromHour.SelectedIndex, FromMinute.SelectedIndex), Utc(td, ToHour.SelectedIndex, ToMinute.SelectedIndex));
    }

    private bool IsRelativeRange => RangeCustom.IsChecked != true;

    // ---- 読み込み ----

    private void Load()
    {
        if (!_ready)
        {
            return;
        }
        ClearMessage();
        _cts?.Cancel();
        _version++;
        _applied = false;
        _pending = null;

        if (CurrentRange() is not { } range)
        {
            return;
        }
        if (range.To <= range.From)
        {
            ShowMessage("終了は開始より後にしてください");
            ShowEmpty("");
            return;
        }
        if (range.To - range.From > HistoryReader.MaxRange)
        {
            // E-12: 読み込まない
            ShowMessage(RangeTooLongText);
            ShowEmpty("");
            return;
        }
        if (!_selectionChosen)
        {
            // 最初は CPU と GPU の温度と使用率(センサーを開く前なら、開いた後の読み込みで選ぶ)
            foreach (var role in new[] { RoleIds.CpuTemperature, RoleIds.CpuLoad, RoleIds.GpuTemperature, RoleIds.GpuLoad })
            {
                if (_services.Catalog.Resolve(role) is { } key && !_selected.Contains(key))
                {
                    _selected.Add(key);
                }
            }
            _selectionChosen = _selected.Count > 0;
        }

        var cts = new CancellationTokenSource();
        _cts = cts;
        var version = _version;
        var folder = _services.Paths.LogFolder(_services.Settings.Log.Folder);
        var keys = _selected.ToList();
        var scatter = _scatter;
        var (x, y) = (_x, _y);
        var progress = new UiProgress(this, version);
        SetOverlay("ログを読み込んでいます", link: false);

        _pending = Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var columns = HistoryReader.ColumnsInRange(folder, range.From, range.To);
            HistoryResult? lines = null;
            IReadOnlyList<SeriesStats?> stats = [];
            ScatterResult? points = null;
            if (!scatter)
            {
                lines = HistoryReader.Read(folder, range.From, range.To, keys, progress, cts.Token);
                // 統計は間引く前の値で出す
                stats = [.. lines.Series.Select(s => SeriesStats.Of(s.TimesUtc, s.Values))];
            }
            else if (x is { } xk && y is { } yk)
            {
                points = HistoryReader.ReadScatter(folder, range.From, range.To, xk, yk, progress, cts.Token);
            }
            return new Outcome(version, range.From, range.To, columns, lines, stats, points, sw.ElapsedMilliseconds);
        }, cts.Token);
        var pending = _pending;
        pending.ContinueWith(_ => Dispatcher.BeginInvoke(() => Complete(pending)), CancellationToken.None,
            TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>進み具合を画面のスレッドへ。古い読み込みの知らせは捨てる。</summary>
    private sealed class UiProgress(HistoryPage page, int version) : IProgress<(int Done, int Total)>
    {
        public void Report((int Done, int Total) value) =>
            page.Dispatcher.BeginInvoke(() =>
            {
                if (page._version == version && !page._applied && value.Total > 0)
                {
                    page.SetOverlay(string.Create(CultureInfo.InvariantCulture, $"ログを読み込んでいます({value.Done} / {value.Total} ファイル)"), link: false);
                }
            });
    }

    private void Complete(Task<Outcome> task)
    {
        if (!ReferenceEquals(task, _pending) || _applied || task.IsCanceled)
        {
            return;
        }
        if (task.Exception?.InnerException is { } error)
        {
            if (error is OperationCanceledException)
            {
                return;
            }
            _applied = true;
            _services.Log.Error(error, "履歴を読み込めませんでした");
            ShowMessage(FirstLine(error.Message));
            ShowEmpty("");
            return;
        }
        var outcome = task.Result;
        if (outcome.Version != _version)
        {
            return;
        }
        _applied = true;
        Apply(outcome);
    }

    private void Apply(Outcome outcome)
    {
        var sw = Stopwatch.StartNew();
        _from = outcome.FromUtc;
        _to = outcome.ToUtc;
        _columns = outcome.Columns;
        // 吹き出しの時刻: 1 日以内は秒まで、それより長いと日付も
        Chart.TimeFormat = StatsTable.TimeFormat(_to - _from);
        RebuildChoices();
        SetOverlay(null, link: false);

        var skipped = 0;
        IReadOnlyList<string> unreadable = [];
        if (outcome.Lines is { } lines)
        {
            // 画面の幅に合わせて間引く(LineChart は画素ごとにもう一度まとめる)
            var buckets = Math.Max(512, (int)Chart.ActualWidth);
            _inputs = [.. lines.Series.Select(s =>
            {
                var (t, v) = Decimator.Decimate(s.TimesUtc, s.Values, buckets);
                return new SeriesInput(NameOf(s.Column.Key, s.Column.Header, s.Column.Kind), s.Column.Kind, t, v);
            })];
            _keys = [.. lines.Series.Select(s => s.Column.Key)];
            _stats = outcome.Stats;
            _hidden.IntersectWith(_keys);
            skipped = lines.SkippedRows;
            unreadable = lines.UnreadableFiles;
        }
        else if (outcome.Scatter is { } scatter)
        {
            skipped = scatter.SkippedRows;
            unreadable = scatter.UnreadableFiles;
        }
        Render(outcome.Scatter);
        RefreshMarkerList();

        var footer = new List<string>(unreadable.Select(f => $"読めないログ: {f}"));
        if (skipped > 0)
        {
            footer.Add(string.Create(CultureInfo.InvariantCulture, $"飛ばした行: {skipped} 行"));
        }
        FooterText.Text = string.Join(Environment.NewLine, footer);
        FooterText.Visibility = footer.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var readMs = outcome.ReadMs;
        var files = _columns.Count;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            _services.Log.Information("履歴を読み込みました(範囲 {Hours:0.#} 時間・列 {Columns}): 読み込み {ReadMs} ms、描画 {DrawMs} ms",
                (outcome.ToUtc - outcome.FromUtc).TotalHours, files, readMs, sw.ElapsedMilliseconds));
    }

    private ScatterResult? _lastScatter;

    /// <summary>手元の結果で描き直す(目印・別名の変更では読み直さない)。</summary>
    private void Render(ScatterResult? scatter = null)
    {
        if (_scatter)
        {
            RenderScatter(scatter ?? _lastScatter);
            return;
        }
        var empty = _columns.Count == 0 || _inputs.All(i => !i.Values.Any(double.IsFinite));
        Chart.EmptyText = empty && _selected.Count > 0 || _columns.Count == 0 ? NoLogText : "";
        Chart.SetData(VisibleSeries(), _from, _to, ChartMarkers());

        if (_columns.Count == 0 || _keys.Count != _inputs.Count)
        {
            Stats.Children.Clear();
            return;
        }
        var slots = SeriesStyle.Slots([.. _inputs.Select(i => i.Kind)]);
        var rows = _inputs.Select((input, i) =>
            new StatsRow(_keys[i], input.Name, input.Kind, slots[i], i < _stats.Count ? _stats[i] : null, _hidden.Contains(_keys[i]))).ToList();
        StatsTable.Fill(Stats, rows, _to - _from, ToggleHidden);
    }

    /// <summary>色と軸は全部の線で決めてから、隠した線を外す(隠しても残りの線の色と軸が変わらない)。</summary>
    private List<ChartSeries> VisibleSeries() =>
        [.. SeriesStyle.Build(_inputs).Where((_, i) => i >= _keys.Count || !_hidden.Contains(_keys[i]))];

    /// <summary>統計の表の行を押した:その線を隠す / 出す(選択は外さない)。表を作り直すので、押した行にフォーカスを戻す。</summary>
    private void ToggleHidden(SensorKey key)
    {
        var hadFocus = Stats.IsKeyboardFocusWithin;
        if (!_hidden.Remove(key))
        {
            _hidden.Add(key);
        }
        Render();
        if (hadFocus)
        {
            Stats.Children.OfType<FrameworkElement>()
                .FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "History.Stats." + key.Identifier)
                ?.Focus();
        }
    }

    private void RenderScatter(ScatterResult? result)
    {
        _lastScatter = result;
        Stats.Children.Clear();
        var xc = Choice(_x);
        var yc = Choice(_y);
        if (result is null || xc is null || yc is null)
        {
            Scatter.SetData([], "", "", v => "", v => "");
            SetOverlay(_columns.Count == 0 ? NoLogText : "", link: false);
            return;
        }
        Scatter.SetData(result.Points, xc.Label, yc.Label,
            v => ValueFormat.Format(xc.Kind, v), v => ValueFormat.Format(yc.Kind, v),
            SeriesStyle.FixedRange(xc.Kind), SeriesStyle.FixedRange(yc.Kind));
        if (_columns.Count == 0)
        {
            SetOverlay(NoLogText, link: false);
        }
        else if (result.Status == ScatterStatus.NotLogged)
        {
            SetOverlay(NotLoggedText, link: true);
        }
        else if (result.Status == ScatterStatus.NoCommonRows)
        {
            SetOverlay(NoCommonRowsText, link: false);
        }
    }

    private void ShowEmpty(string text)
    {
        _inputs = [];
        _keys = [];
        _stats = [];
        _lastScatter = null;
        Chart.EmptyText = text;
        Chart.SetData([], _from, _to);
        Scatter.SetData([], "", "", v => "", v => "");
        Stats.Children.Clear();
        SetOverlay(null, link: false);
        FooterText.Visibility = Visibility.Collapsed;
    }

    private void SetOverlay(string? text, bool link)
    {
        OverlayText.Text = text ?? "";
        Overlay.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        ChangeLogTargetButton.Visibility = link ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>今の別名を meta の key から引く。一覧に無い鍵は、ログの見出しから単位を外した物。</summary>
    private string NameOf(SensorKey key, string header, SensorKind kind)
    {
        if (_services.Catalog.Find(key) is not null)
        {
            return _services.Catalog.DisplayName(key);
        }
        var suffix = $" [{ValueFormat.Unit(kind)}]";
        return header.EndsWith(suffix, StringComparison.Ordinal) ? header[..^suffix.Length] : header;
    }

    // ---- 値の選択 ----

    private void RebuildChoices()
    {
        var items = new List<object>(_columns.Count + 8);
        foreach (var group in _columns.GroupBy(c => c.Device).OrderBy(g => g.Key is { } d ? (int)d : int.MaxValue))
        {
            items.Add(new ColumnGroup(group.Key is { } d ? PageInfo.Title(PageInfo.ForDevice(d)) : "その他"));
            foreach (var c in group)
            {
                items.Add(new ColumnItem(c.Key, c.Kind, NameOf(c.Key, c.Header, c.Kind)) { IsChecked = _selected.Contains(c.Key) });
            }
        }
        // 列が同じならチェックだけ合わせる(作り直すとスクロールとフォーカスが先頭へ飛ぶ)
        var stamp = string.Join('|', items.Select(i => i is ColumnItem c ? c.Key.Identifier + "=" + c.Name : ((ColumnGroup)i).Text));
        if (stamp == _choiceStamp && Sensors.ItemsSource is List<object> current)
        {
            foreach (var c in current.OfType<ColumnItem>())
            {
                c.IsChecked = _selected.Contains(c.Key);
            }
        }
        else
        {
            _choiceStamp = stamp;
            Sensors.ItemsSource = items;
        }

        SensorsEmpty.Visibility = !_scatter && _columns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // 散布図の候補: ログにある列のあとに、ログに無いセンサー(選ぶと案内が出る)
        var logged = _columns.Select(c => new ScatterChoice(c.Key, c.Kind, NameOf(c.Key, c.Header, c.Kind), true)).ToList();
        var known = logged.Select(c => c.Key).ToHashSet();
        var others = _services.Catalog.Sensors.Where(s => !known.Contains(s.Key))
            .Select(s => new ScatterChoice(s.Key, s.Kind, _services.Catalog.DisplayName(s.Key), false));
        var choices = logged.Concat(others).ToList();
        if (_x is null)
        {
            _x = _services.Catalog.Resolve(RoleIds.CpuTemperature);
        }
        if (_y is null)
        {
            _y = logged.FirstOrDefault(c => c.Kind == SensorKind.Fan)?.Key ?? _services.Catalog.Resolve(RoleIds.CpuLoad);
        }
        _updatingChoices = true;
        try
        {
            XBox.ItemsSource = choices;
            YBox.ItemsSource = choices;
            XBox.SelectedItem = choices.FirstOrDefault(c => c.Key == _x);
            YBox.SelectedItem = choices.FirstOrDefault(c => c.Key == _y);
        }
        finally
        {
            _updatingChoices = false;
        }
    }

    private ScatterChoice? Choice(SensorKey? key) =>
        key is { } k ? (XBox.ItemsSource as IEnumerable<ScatterChoice>)?.FirstOrDefault(c => c.Key == k) : null;

    private void OnColumnClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ColumnItem item)
        {
            return;
        }
        ClearMessage();
        if (!item.IsChecked)
        {
            _selected.Remove(item.Key);
            _hidden.Remove(item.Key);
            Load();
            return;
        }
        // FR-24: 8 本まで・単位は 2 種類まで(FR-12 と同じ)
        var kinds = _columns.Where(c => _selected.Contains(c.Key)).Select(c => c.Kind).ToList();
        if (SeriesRules.Message(SeriesRules.CanAdd(kinds, item.Kind)) is { } message)
        {
            item.IsChecked = false;
            ShowMessage(message);
            return;
        }
        _selected.Add(item.Key);
        Load();
    }

    private void OnModeChecked(object sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }
        _scatter = ModeScatter.IsChecked == true;
        Sensors.Visibility = _scatter ? Visibility.Collapsed : Visibility.Visible;
        ScatterPicker.Visibility = _scatter ? Visibility.Visible : Visibility.Collapsed;
        Chart.Visibility = _scatter ? Visibility.Collapsed : Visibility.Visible;
        Scatter.Visibility = _scatter ? Visibility.Visible : Visibility.Collapsed;
        SensorsHeading.Text = _scatter ? "散布図の値" : "値";
        ZoomHint.Visibility = _scatter ? Visibility.Collapsed : Visibility.Visible;
        Load();
    }

    private void OnScatterAxisChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingChoices || !_ready)
        {
            return;
        }
        _x = (XBox.SelectedItem as ScatterChoice)?.Key;
        _y = (YBox.SelectedItem as ScatterChoice)?.Key;
        Load();
    }

    private void OnChangeLogTarget(object sender, RoutedEventArgs e) => _navigator.Go(PageId.Settings, SettingsSection.SamplingAndLog);

    // ---- 目印(FR-67) ----

    private IReadOnlyList<ChartMarker> ChartMarkers()
    {
        var list = new List<ChartMarker>();
        foreach (var s in _services.Sessions.Sessions)
        {
            list.Add(new ChartMarker(s.StartedAtUtc, $"{s.Name} 開始", "Brush.Temp"));
            list.Add(new ChartMarker(s.EndedAtUtc, $"{s.Name} 終了", "Brush.Temp"));
        }
        if (_services.Sessions.Active is { } active)
        {
            list.Add(new ChartMarker(active.StartedAtUtc, $"{active.Name} 開始", "Brush.Temp"));
        }
        list.AddRange(_services.Markers.All.Select(m => new ChartMarker(m.AtUtc, m.Label, "Brush.Accent")));
        return [.. list.Where(m => m.At >= _from && m.At <= _to).OrderBy(m => m.At)];
    }

    private void RefreshMarkers()
    {
        if (!_applied)
        {
            return;
        }
        // ホットキーで今の時刻に付けた目印も見えるよう、表示中の「直近」の範囲は読み直す(AC-68)
        if (_visible && IsRelativeRange && _services.Clock.UtcNow > _to)
        {
            Load();
            return;
        }
        RefreshMarkerList();
        if (!_scatter)
        {
            Chart.SetData(VisibleSeries(), _from, _to, ChartMarkers());
        }
    }

    private void OnZoomToMarker(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MarkerRow row)
        {
            Zoom(row.AtUtc - MarkerZoomHalf, row.AtUtc + MarkerZoomHalf);
        }
    }

    /// <summary>範囲の中の手で付けた目印(新しい順)。</summary>
    private void RefreshMarkerList()
    {
        _markerRows.Clear();
        foreach (var m in _services.Markers.All.Where(m => m.AtUtc >= _from && m.AtUtc <= _to).OrderByDescending(m => m.AtUtc))
        {
            _markerRows.Add(new MarkerRow(m.Id, m.AtUtc, m.Label));
        }
    }

    private void OnAddMarker(object sender, RoutedEventArgs e)
    {
        _services.AddMarker();
    }

    private void OnRemoveMarker(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MarkerRow row)
        {
            _services.RemoveMarker(row.Id);
        }
    }

    private void OnMarkerLabelKeyDown(object sender, KeyEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MarkerRow row)
        {
            return;
        }
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitLabel(row);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            row.Label = row.SavedLabel;
        }
    }

    private void OnMarkerLabelLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MarkerRow row)
        {
            CommitLabel(row);
        }
    }

    private void CommitLabel(MarkerRow row)
    {
        var label = row.Label.Trim();
        if (label == row.SavedLabel)
        {
            return;
        }
        if (!MarkerStore.IsValidLabel(label))
        {
            ShowMessage("目印のラベルは 1〜30 文字です");
            row.Label = row.SavedLabel;
            return;
        }
        ClearMessage();
        row.SavedLabel = label;
        _services.RenameMarker(row.Id, label);
    }

    // ---- 上部の操作 ----

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var folder = _services.Paths.LogFolder(_services.Settings.Log.Folder);
        try
        {
            Directory.CreateDirectory(folder);
            using var process = Process.Start(new ProcessStartInfo { FileName = "explorer.exe", ArgumentList = { folder }, UseShellExecute = false });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            _services.Log.Warning(ex, "ログのフォルダを開けませんでした");
            ShowMessage(FirstLine(ex.Message));
        }
    }

    private void OnExport(object sender, RoutedEventArgs e) =>
        ImageExport.SaveWithDialog(ChartCard, _services, _scatter ? "散布図" : "履歴", Window.GetWindow(this));

    private void ShowMessage(string text)
    {
        MessageText.Text = text;
        MessageText.Visibility = Visibility.Visible;
    }

    private void ClearMessage()
    {
        MessageText.Text = "";
        MessageText.Visibility = Visibility.Collapsed;
    }

    private static string FirstLine(string text)
    {
        var i = text.IndexOfAny(['\r', '\n']);
        return i < 0 ? text : text[..i];
    }
}
