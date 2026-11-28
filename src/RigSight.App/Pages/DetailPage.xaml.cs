// 詳細ページ(SCR-03): 1区分のセンサーの表・仕様の表・リアルタイムのグラフ。ストレージは寿命の「推移」も出す。
// 表の行は OnShown・OnCatalogChanged で作り、OnSample では値の文字とグラフだけを更新する(仕様書 FR-10〜FR-17・FR-58・FR-93)。
// 別名・隠す・代表センサーは AppServices に渡し、その後の CatalogChanged で表を作り直す。
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RigSight.App.Controls;
using RigSight.App.Pages.Detail;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Records;

namespace RigSight.App.Pages;

public partial class DetailPage : UserControl, IPage
{
    /// <summary>窓の幅 1180 px からナビゲーションと余白を引いた、ページの幅の境目(画面設計書 6)。</summary>
    private const double NarrowWidth = 910;

    private const string NoSensorsText = "この区分のセンサーは見つかりませんでした";
    private const string NoSeriesText = "グラフに出せるセンサーがありません";
    private const string EmptyChartText = "表の「グラフに足す」で線を足せます";
    private const string NotebookNote = "ノート PC では、ファンと電圧は EC(組み込みコントローラー)が受け持つことが多く、LHM で読めない機種があります。仕様の欄は WMI から読めています。";

    private readonly AppServices _services;
    private readonly DeviceKind _device;
    private readonly List<SensorKey> _series = [];
    private List<SensorRow> _rows = [];
    private List<object> _items = [];
    private string? _unitId;
    private bool _built;
    private bool _seriesChosen;
    private bool _paused;
    private bool _trend;
    private bool? _narrow;
    private int _rangeSeconds = 300;
    private string _legendStamp = "";
    private double? _vramShown;

    public DetailPage(AppServices services, INavigator navigator, DeviceKind device)
    {
        _ = navigator; // 詳細から別のページへ移る操作は無い(契約の引数として受け取る)
        _services = services;
        _device = device;
        InitializeComponent();
        TitleText.Text = PageInfo.Title(PageInfo.ForDevice(device));
        HistoryGroup.Visibility = device == DeviceKind.Storage ? Visibility.Visible : Visibility.Collapsed;
        Chart.TimeFormat = "HH:mm:ss";
        services.StaticChanged += () =>
        {
            if (_built)
            {
                RefreshSpec();
            }
        };
        // 文字を大きくしたときは、表の名前の列が潰れないよう、境目の幅も同じ倍率で広げる
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width < NarrowWidth * Dashboard.Ui.TextScale());
        // Ctrl+F で「名前で探す」へ
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && FilterRow.Visibility == Visibility.Visible)
            {
                e.Handled = true;
                FilterBox.Focus();
                FilterBox.SelectAll();
            }
        };
        Sensors.LayoutUpdated += (_, _) => AlignHeader();
        ApplyLayout(false);
    }

    // ---- IPage ----

    public void OnShown(object? arg)
    {
        if (!_built)
        {
            _built = true;
            Rebuild();
            return;
        }
        RefreshSpec();
        UpdateValues(_services.Hub.Latest);
        UpdateChart();
    }

    public void OnHidden()
    {
        foreach (var row in _rows.Where(r => r.IsEditing))
        {
            row.IsEditing = false;
        }
    }

    public void OnSample(SampleBatch batch)
    {
        UpdateValues(batch);
        if (!_paused && !_trend)
        {
            UpdateChart(batch.UtcAt);
        }
        if (_device == DeviceKind.Gpu && VramTotal() != _vramShown)
        {
            RefreshSpec();
        }
    }

    public void OnCatalogChanged()
    {
        if (_built)
        {
            Rebuild();
        }
    }

    // ---- 撮影・試験用 ----

    /// <summary>「名前で探す」に文字を入れる(撮影用)。</summary>
    internal void SetFilter(string text) => FilterBox.Text = text;

    /// <summary>ストレージの「推移」を出す(撮影用)。</summary>
    internal void ShowTrend()
    {
        TrendChip.IsChecked = true;
        RenderTrend();
    }

    // ---- 表の組み立て ----

    private IReadOnlyList<SensorInfo> UnitSensors(SensorCatalog catalog) =>
    [
        .. catalog.ByDevice(_device).Where(s => !s.Key.IsSynthetic && (_unitId is null || s.HardwareIdentifier == _unitId)),
    ];

    private void Rebuild()
    {
        var catalog = _services.Catalog;
        BuildUnits(catalog);

        var sensors = UnitSensors(catalog);
        var hiddenCount = sensors.Count(s => _services.IsHidden(s.Key));
        ShowHiddenBox.Content = string.Create(CultureInfo.InvariantCulture, $"隠した行を表示({hiddenCount} 行)");
        ShowHiddenBox.IsEnabled = hiddenCount > 0 || ShowHiddenBox.IsChecked == true;
        var showHidden = ShowHiddenBox.IsChecked == true;

        // ハードウェア → 種類(9.3 の順。日本語名が同じ Data と SmallData は1つの組)
        var order = catalog.Units(_device).Select((u, i) => (u.HardwareIdentifier, i)).ToDictionary(p => p.HardwareIdentifier, p => p.i);
        var visible = sensors.Where(s => showHidden || !_services.IsHidden(s.Key)).ToList();
        var multiHardware = visible.Select(s => s.HardwareIdentifier).Distinct().Count() > 1;
        var items = new List<object>(visible.Count + 16);
        var rows = new List<SensorRow>(visible.Count);
        foreach (var hw in visible.GroupBy(s => s.HardwareIdentifier).OrderBy(g => order.GetValueOrDefault(g.Key, int.MaxValue)))
        {
            if (multiHardware)
            {
                items.Add(new GroupRow(hw.First().HardwareName, 0));
            }
            foreach (var kind in hw.GroupBy(s => ValueFormat.KindLabel(s.Kind)).OrderBy(g => g.Min(s => (int)s.Kind)))
            {
                items.Add(new GroupRow(kind.Key, 1));
                foreach (var s in kind)
                {
                    var row = new SensorRow(s, catalog.DisplayName(s.Key), _services.IsHidden(s.Key));
                    rows.Add(row);
                    items.Add(row);
                }
            }
        }
        _rows = rows;
        _items = items;

        // グラフの系列: 一覧から消えた物は外す。最初は、その台の温度と使用率(代表センサーを優先)
        _series.RemoveAll(k => catalog.Find(k) is null);
        if (!_seriesChosen && sensors.Count > 0)
        {
            _seriesChosen = true;
            _series.Clear();
            foreach (var kind in new[] { SensorKind.Temperature, SensorKind.Load })
            {
                if (DefaultSensor(catalog, sensors, kind) is { } key)
                {
                    _series.Add(key);
                }
            }
        }
        UpdateSeriesIndexes();
        UpdateStatus(catalog);
        ApplyFilter();
        RefreshSpec();
        UpdateValues(_services.Hub.Latest);
        UpdateChart();
        if (_trend)
        {
            RenderTrend();
        }
    }

    private SensorKey? DefaultSensor(SensorCatalog catalog, IReadOnlyList<SensorInfo> pool, SensorKind kind)
    {
        var inPool = pool.Select(s => s.Key).ToHashSet();
        foreach (var role in Roles.All.Where(r => r.Device == _device && r.Kind == kind && !r.IsList))
        {
            if (catalog.Resolve(role.Id) is { } key && inPool.Contains(key))
            {
                return key;
            }
        }
        return pool.FirstOrDefault(s => s.Kind == kind)?.Key;
    }

    private void BuildUnits(SensorCatalog catalog)
    {
        var units = catalog.Units(_device);
        var switchable = _device is DeviceKind.Gpu or DeviceKind.Storage && units.Count >= 2;
        if (!switchable)
        {
            _unitId = null;
            UnitsGroup.Visibility = Visibility.Collapsed;
            UnitsPanel.Children.Clear();
            ModelText.Text = units.Count == 1 ? units[0].Name : "";
            return;
        }
        if (_unitId is null || units.All(u => u.HardwareIdentifier != _unitId))
        {
            // E-28: GPU の最初の表示は主の GPU
            _unitId = _device == DeviceKind.Gpu && catalog.PrimaryGpuHardwareId is { } primary ? primary : units[0].HardwareIdentifier;
            _seriesChosen = false;
        }
        UnitsPanel.Children.Clear();
        foreach (var unit in units)
        {
            var chip = new RadioButton
            {
                Content = unit.Name,
                GroupName = "DetailUnits" + _device,
                IsChecked = unit.HardwareIdentifier == _unitId,
                Tag = unit.HardwareIdentifier,
            };
            chip.SetResourceReference(StyleProperty, "Style.Chip");
            chip.Checked += OnUnitChecked;
            UnitsPanel.Children.Add(chip);
        }
        UnitsGroup.Visibility = Visibility.Visible;
        ModelText.Text = "";
    }

    private void OnUnitChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string id } && id != _unitId)
        {
            _unitId = id;
            _seriesChosen = false;
            ClearMessage();
            Rebuild();
        }
    }

    private void UpdateStatus(SensorCatalog catalog)
    {
        var statuses = _services.Hub.Statuses;
        var status = statuses.FirstOrDefault(s => s.Device == _device);
        // 区分の成否がまだ無い = センサーを開いている最中(9.7 の「読み込み中」)
        var loading = statuses.Count == 0;
        var failed = status is { Opened: false };
        var empty = !loading && !catalog.ByDevice(_device).Any(s => !s.Key.IsSynthetic);
        var showStatus = loading || failed || empty;
        StatusPanel.Visibility = showStatus ? Visibility.Visible : Visibility.Collapsed;
        Sensors.Visibility = HeaderRow.Visibility = showStatus ? Visibility.Collapsed : Visibility.Visible;
        ShowHiddenBox.Visibility = ResetButton.Visibility = FilterRow.Visibility = showStatus ? Visibility.Collapsed : Visibility.Visible;
        ChartCard.Visibility = showStatus ? Visibility.Collapsed : Visibility.Visible;
        SpecCard.Margin = new Thickness(0, showStatus ? 0 : 16, 0, 0);
        if (loading)
        {
            StatusText.Text = "センサーを読み込んでいます";
            StatusNote.Text = "";
            StatusNote.Visibility = Visibility.Collapsed;
            OpenAppLogButton.Visibility = Visibility.Collapsed;
        }
        else if (failed)
        {
            StatusText.Text = $"取得できませんでした: {status!.ErrorFirstLine}";
            StatusNote.Text = "";
            StatusNote.Visibility = Visibility.Collapsed;
            OpenAppLogButton.Visibility = Visibility.Visible;
        }
        else if (empty)
        {
            StatusText.Text = NoSensorsText;
            StatusNote.Text = _device == DeviceKind.Motherboard ? NotebookNote : "";
            StatusNote.Visibility = _device == DeviceKind.Motherboard ? Visibility.Visible : Visibility.Collapsed;
            OpenAppLogButton.Visibility = Visibility.Collapsed;
        }
    }

    // ---- 値とグラフ ----

    private void UpdateValues(SampleBatch? batch)
    {
        foreach (var row in _rows)
        {
            row.Update(batch?.Values.GetValueOrDefault(row.Key), _services.Ring.Stats(row.Key));
        }
    }

    private void UpdateSeriesIndexes()
    {
        var catalog = _services.Catalog;
        var slots = SeriesStyle.Slots([.. _series.Select(k => catalog.Find(k)?.Kind ?? SensorKind.Other)]);
        foreach (var row in _rows)
        {
            var i = _series.IndexOf(row.Key);
            row.SeriesIndex = i < 0 ? -1 : slots[i];
        }
    }

    private void UpdateChart(DateTime? latestUtc = null)
    {
        if (_trend)
        {
            return;
        }
        var catalog = _services.Catalog;
        var end = latestUtc ?? _services.Hub.Latest?.UtcAt ?? _services.Clock.UtcNow;
        var inputs = new List<SeriesInput>(_series.Count);
        var keys = new List<SensorKey>(_series.Count);
        foreach (var key in _series)
        {
            if (catalog.Find(key) is not { } info)
            {
                continue;
            }
            keys.Add(key);
            var points = _services.Ring.Snapshot(key, _rangeSeconds);
            var times = new DateTime[points.Count];
            var values = new double[points.Count];
            for (var i = 0; i < points.Count; i++)
            {
                times[i] = points[i].UtcAt;
                values[i] = points[i].Value ?? double.NaN;
            }
            inputs.Add(new SeriesInput(catalog.DisplayName(key), info.Kind, times, values));
        }
        Chart.EmptyText = _series.Count == 0 ? EmptyChartText : NoSeriesText;
        Chart.SetData(SeriesStyle.Build(inputs), end.AddSeconds(-_rangeSeconds), end);
        ClearChartButton.IsEnabled = _series.Count > 0;
        var stamp = string.Join('|', inputs.Select((i, n) => keys[n].Identifier + "=" + i.Name + i.Kind));
        if (stamp != _legendStamp)
        {
            _legendStamp = stamp;
            // 凡例の「×」でその線を外す(表の「グラフ中」を探して押さなくてよい)
            SeriesStyle.FillLegend(Legend, inputs, n => RemoveSeries(keys[n]));
        }
    }

    private void RemoveSeries(SensorKey key)
    {
        ClearMessage();
        if (_series.Remove(key))
        {
            UpdateSeriesIndexes();
            UpdateChart();
        }
    }

    private void OnClearChart(object sender, RoutedEventArgs e)
    {
        ClearMessage();
        _series.Clear();
        UpdateSeriesIndexes();
        UpdateChart();
    }

    private void OnChartButton(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SensorRow row)
        {
            ToggleChart(row);
        }
    }

    private void ToggleChart(SensorRow row)
    {
        ClearMessage();
        if (row.InChart)
        {
            _series.Remove(row.Key);
        }
        else
        {
            var catalog = _services.Catalog;
            var kinds = _series.Select(k => catalog.Find(k)?.Kind).OfType<SensorKind>().ToList();
            var result = SeriesRules.CanAdd(kinds, row.Info.Kind);
            if (SeriesRules.Message(result) is { } message)
            {
                ShowMessage(message);
                return;
            }
            _series.Add(row.Key);
        }
        UpdateSeriesIndexes();
        UpdateChart();
    }

    private void OnRangeChanged(object sender, RoutedEventArgs e)
    {
        _rangeSeconds = sender == Range60 ? 60 : sender == Range600 ? 600 : 300;
        if (_built)
        {
            UpdateChart();
        }
    }

    private void OnPauseChanged(object sender, RoutedEventArgs e)
    {
        // 取得とログは止めない。取得のたびの描き直しだけを止める(FR-13)
        _paused = PauseButton.IsChecked == true;
    }

    // ---- ストレージの推移(FR-93) ----

    private void OnHistoryModeChanged(object sender, RoutedEventArgs e)
    {
        if (TrendChip is null || NowChip is null)
        {
            return; // InitializeComponent の途中
        }
        _trend = TrendChip.IsChecked == true;
        Chart.Visibility = Legend.Visibility = _trend ? Visibility.Collapsed : Visibility.Visible;
        RangeGroup.Visibility = PauseButton.Visibility = _trend ? Visibility.Collapsed : Visibility.Visible;
        TrendPanel.Visibility = TrendRates.Visibility = _trend ? Visibility.Visible : Visibility.Collapsed;
        if (_trend)
        {
            RenderTrend();
        }
        else
        {
            UpdateChart();
        }
    }

    private void RenderTrend()
    {
        var units = _services.Catalog.Units(DeviceKind.Storage);
        var unit = units.FirstOrDefault(u => u.HardwareIdentifier == _unitId) ?? units.FirstOrDefault();
        var today = DateOnly.FromDateTime(_services.Clock.UtcNow.ToLocalTime());
        static DateTime Utc(DateOnly d) => d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();

        var key = unit is null ? "" : StorageHistory.DriveKey(unit.HardwareIdentifier, unit.Name);
        var entries = unit is null ? [] : _services.StorageHistory.Entries(key).OrderBy(e => e.Date).ToList();
        var times = entries.Select(e => Utc(e.Date)).ToArray();
        double[] Values(Func<StorageHistoryEntry, double?> pick) => [.. entries.Select(e => pick(e) ?? double.NaN)];

        var first = entries.Count > 0 && entries[0].Date < today.AddDays(-30) ? entries[0].Date : today.AddDays(-30);
        var (from, to) = (Utc(first), Utc(today));

        // 9.4: Remaining Life が無いときは Percentage Used を「寿命の消費」として出す(100 から引いて直さない)
        var hasRemaining = entries.Any(e => e.RemainingLifePct is not null);
        var lifeName = hasRemaining ? "残り寿命" : "寿命の消費";
        TrendWrittenLabel.Text = "書き込み量(TB)";
        TrendLifeLabel.Text = lifeName + "(%)";
        TrendTempLabel.Text = "最高温度(°C)";

        ChartSeries One(string name, string unitText, double[] values, string brush, (double, double)? range, string format) => new()
        {
            Name = name,
            Unit = unitText,
            Times = times,
            Values = values,
            BrushKey = brush,
            ThicknessKey = "Line.Series",
            Range = range,
            Format = v => v.ToString(format, CultureInfo.InvariantCulture),
        };
        TrendWritten.SetData([One("書き込み量", "TB", Values(e => e.DataWrittenTb), "Brush.Series3", null, "F2")], from, to);
        TrendLife.SetData([One(lifeName, "%", Values(e => hasRemaining ? e.RemainingLifePct : e.PercentageUsedPct), "Brush.Load", (0, 100), "F1")], from, to);
        TrendTemp.SetData([One("最高温度", "°C", Values(e => e.MaxTempC), "Brush.Temp", null, "F1")], from, to);

        // D-32: 残りの日数は出さない。1日あたりの書き込み量だけ
        string Rate(int days) => unit is not null && _services.StorageHistory.WrittenTbPerDay(key, days) is { } tb
            ? (tb * 1024).ToString("F1", CultureInfo.InvariantCulture) + " GB"
            : ValueFormat.NoValue;
        Rate30Text.Text = $"直近 30 日の1日あたりの書き込み量  {Rate(30)}";
        Rate90Text.Text = $"直近 90 日の1日あたりの書き込み量  {Rate(90)}";
    }

    // ---- 仕様の表 ----

    private double? VramTotal()
    {
        if (_device != DeviceKind.Gpu)
        {
            return null;
        }
        var catalog = _services.Catalog;
        var key = catalog.Resolve(RoleIds.GpuVramTotal);
        if (_unitId is not null && key is { } k && catalog.Find(k)?.HardwareIdentifier != _unitId)
        {
            // 主でない GPU は、その台の同じ名前のセンサー
            var name = Roles.Find(RoleIds.GpuVramTotal)!.Candidates[0];
            key = catalog.ByDevice(DeviceKind.Gpu).FirstOrDefault(s => s.HardwareIdentifier == _unitId && s.Kind == SensorKind.SmallData && s.LhmName == name)?.Key;
        }
        return key is { } found ? _services.Value(found) : null;
    }

    private void RefreshSpec()
    {
        var info = _services.Static;
        var loaded = _services.StaticLoaded;
        _vramShown = VramTotal();
        var diskName = _device == DeviceKind.Storage && _unitId is not null
            ? _services.Catalog.Units(DeviceKind.Storage).FirstOrDefault(u => u.HardwareIdentifier == _unitId)?.Name
            : null;
        var lines = new List<SpecLine>(SpecText.For(_device, info, loaded, _vramShown, diskName))
        {
            new("全体", "", IsHeading: true),
        };
        lines.AddRange(SpecText.Overall(info, _services.PawnIo, loaded));

        SpecGrid.Children.Clear();
        SpecGrid.RowDefinitions.Clear();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            SpecGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (line.IsHeading)
            {
                var heading = new TextBlock { Text = line.Label, FontWeight = FontWeights.Bold, Margin = new Thickness(0, i == 0 ? 0 : 12, 0, 4) };
                heading.SetResourceReference(TextBlock.FontSizeProperty, "Type.Table");
                heading.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Sub");
                Grid.SetRow(heading, i);
                Grid.SetColumnSpan(heading, 2);
                SpecGrid.Children.Add(heading);
                continue;
            }
            var label = new TextBlock { Text = line.Label, Margin = new Thickness(0, 4, 16, 4), VerticalAlignment = VerticalAlignment.Top };
            label.SetResourceReference(TextBlock.FontSizeProperty, "Type.Table");
            label.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Sub");
            var value = new TextBlock { Text = line.Value, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
            value.SetResourceReference(TextBlock.FontSizeProperty, "Type.Table");
            value.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
            Grid.SetRow(label, i);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            SpecGrid.Children.Add(label);
            SpecGrid.Children.Add(value);
        }
    }

    private void OnCopySpec(object sender, RoutedEventArgs e)
    {
        var catalog = _services.Catalog;
        var vram = catalog.Resolve(RoleIds.GpuVramTotal) is { } key ? _services.Value(key) : null;
        try
        {
            Clipboard.SetText(SpecText.CopyText(_services.Static, _services.PawnIo, _services.StaticLoaded, vram));
            ClearMessage();
        }
        catch (ExternalException ex)
        {
            _services.Log.Warning(ex, "仕様をクリップボードに入れられませんでした");
            ShowMessage(FirstLine(ex.Message));
        }
    }

    // ---- 右クリックのメニュー(別名・隠す・代表センサー)----

    private void OnSensorsContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var row = FindRow(e.OriginalSource as DependencyObject);
        var menu = Sensors.ContextMenu;
        menu.Items.Clear();
        if (row is null || row.IsEditing)
        {
            e.Handled = true;
            return;
        }
        Sensors.SelectedItem = row;
        menu.Items.Add(MenuItemFor("別名を付ける", () => BeginEdit(row)));
        menu.Items.Add(MenuItemFor(row.IsHidden ? "表示する" : "隠す", () => _services.SetSensorHidden(row.Key, !row.IsHidden)));

        var catalog = _services.Catalog;
        var roles = Roles.All.Where(r => r.Device == _device && r.Kind == row.Info.Kind && !r.IsList && !r.Synthetic).ToList();
        if (roles.Count > 0)
        {
            var parent = new MenuItem { Header = "代表センサーにする" };
            foreach (var role in roles)
            {
                var item = MenuItemFor(role.Label, () => Apply(_services.SetRepresentative(role.Id, row.Key)));
                item.IsChecked = catalog.Representative(role.Id) == row.Key;
                parent.Items.Add(item);
            }
            parent.Items.Add(new Separator());
            foreach (var role in roles)
            {
                var header = roles.Count == 1 ? "自動に戻す" : $"「{role.Label}」を自動に戻す";
                var item = MenuItemFor(header, () => Apply(_services.SetRepresentative(role.Id, null)));
                item.IsEnabled = _services.Settings.Representatives.ContainsKey(role.Id);
                parent.Items.Add(item);
            }
            menu.Items.Add(parent);
        }
    }

    /// <summary>キーボードだけで操作する: Enter / Space でグラフに足す・外す、F2 で別名(右クリックのメニューは Shift+F10)。</summary>
    private void OnSensorsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox || Sensors.SelectedItem is not SensorRow row || row.IsEditing)
        {
            return;
        }
        if (e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            ToggleChart(row);
        }
        else if (e.Key == Key.F2)
        {
            e.Handled = true;
            BeginEdit(row);
        }
    }

    private static MenuItem MenuItemFor(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private static SensorRow? FindRow(DependencyObject? d)
    {
        while (d is not null)
        {
            switch (d)
            {
                case FrameworkElement { DataContext: SensorRow row }:
                    return row;
                case FrameworkContentElement { DataContext: SensorRow row2 }:
                    return row2;
                case ListBox:
                    return null;
            }
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>保存に失敗したら理由を出し、画面の値を保存前に戻す。</summary>
    private void Apply(bool saved)
    {
        if (saved)
        {
            ClearMessage();
            return;
        }
        ShowMessage(_services.LastSaveError ?? "保存できませんでした");
        _services.ReloadSettings();
    }

    // ---- 別名の入力 ----

    private void BeginEdit(SensorRow row)
    {
        foreach (var other in _rows.Where(r => r.IsEditing && r != row))
        {
            other.IsEditing = false;
        }
        row.EditText = row.Name;
        row.IsEditing = true;
        Sensors.ScrollIntoView(row);
    }

    private void OnAliasVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox { IsVisible: true } box)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                box.Focus();
                box.SelectAll();
            });
        }
    }

    private void OnAliasKeyDown(object sender, KeyEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SensorRow row)
        {
            return;
        }
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitEdit(row);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            row.IsEditing = false;
        }
    }

    private void OnAliasLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SensorRow { IsEditing: true } row)
        {
            CommitEdit(row);
        }
    }

    private void CommitEdit(SensorRow row)
    {
        row.IsEditing = false;
        var text = row.EditText.Trim();
        // 空、または LHM の名前そのままなら別名を消す(FR-14)
        string? alias = text.Length == 0 || text == row.Info.LhmName ? null : text;
        var current = _services.Settings.Aliases.GetValueOrDefault(row.Key.Identifier);
        if (alias == current)
        {
            return;
        }
        if (alias is not null && !Aliases.IsValid(alias))
        {
            ShowMessage("別名は 1〜32 文字です");
            return;
        }
        Apply(_services.SetAlias(row.Key, alias));
    }

    // ---- 名前で探す ----

    /// <summary>表を「名前で探す」の文字で絞る。行は作り直さず、並べる物だけを替える(仮想化は保つ)。</summary>
    private void ApplyFilter()
    {
        var query = FilterBox.Text;
        var shown = SensorFilter.Apply(_items, query);
        Sensors.ItemsSource = shown;
        var shownRows = SensorFilter.CountRows(shown);
        FilterCount.Text = SensorFilter.CountText(shownRows, SensorFilter.CountRows(_items), query);
        FilterHint.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        // 合う行が無いときは、列の見出しの代わりに「合うセンサーはありません」を出す(表の状態の帯が出ている間は出さない)
        var noMatch = shownRows == 0 && !string.IsNullOrWhiteSpace(query) && Sensors.Visibility == Visibility.Visible;
        NoMatchText.Visibility = noMatch ? Visibility.Visible : Visibility.Collapsed;
        HeaderRow.Visibility = Sensors.Visibility == Visibility.Visible && !noMatch ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        if (_built)
        {
            ApplyFilter();
        }
        else
        {
            FilterHint.Visibility = FilterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>Esc で空に戻す。Enter と下の矢印で、表の最初の行へ移る。</summary>
    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && FilterBox.Text.Length > 0)
        {
            e.Handled = true;
            FilterBox.Text = "";
        }
        else if (e.Key is Key.Enter or Key.Down && Sensors.ItemsSource is List<object> shown && shown.OfType<SensorRow>().FirstOrDefault() is { } first)
        {
            e.Handled = true;
            Sensors.SelectedItem = first;
            Sensors.ScrollIntoView(first);
            Sensors.UpdateLayout();
            (Sensors.ItemContainerGenerator.ContainerFromItem(first) as ListBoxItem)?.Focus();
        }
    }

    // ---- 上部の操作 ----

    private void OnShowHiddenChanged(object sender, RoutedEventArgs e)
    {
        if (_built)
        {
            Rebuild();
        }
    }

    private void OnResetStats(object sender, RoutedEventArgs e)
    {
        _services.ResetStats();
        UpdateValues(_services.Hub.Latest);
    }

    private void OnRescan(object sender, RoutedEventArgs e) => _services.Rescan();

    private void OnExport(object sender, RoutedEventArgs e) =>
        ImageExport.SaveWithDialog(RightPane, _services, PageInfo.Title(PageInfo.ForDevice(_device)), Window.GetWindow(this));

    private void OnOpenAppLog(object sender, RoutedEventArgs e)
    {
        var folder = _services.Paths.AppLogFolder;
        try
        {
            Directory.CreateDirectory(folder);
            using var process = Process.Start(new ProcessStartInfo { FileName = "explorer.exe", ArgumentList = { folder }, UseShellExecute = false });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            _services.Log.Warning(ex, "applog のフォルダを開けませんでした");
            ShowMessage(FirstLine(ex.Message));
        }
    }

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

    // ---- 並び ----

    /// <summary>幅が狭いときは右の列(グラフと仕様)を表の下に回す。表は * の行に置いて仮想化を保つ。</summary>
    private void ApplyLayout(bool narrow)
    {
        if (_narrow == narrow)
        {
            return;
        }
        _narrow = narrow;
        var star = new GridLength(1, GridUnitType.Star);
        LeftColumn.Width = narrow ? star : new GridLength(3, GridUnitType.Star);
        GapColumn.Width = new GridLength(narrow ? 0 : 24);
        RightColumn.Width = narrow ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
        // 狭いときは表に 3/5 の高さを渡す(半分ずつだと、探す欄と見出しの下に数行しか残らない)。グラフと仕様は下でスクロールする
        TopRow.Height = narrow ? new GridLength(3, GridUnitType.Star) : star;
        GapRow.Height = new GridLength(narrow ? 16 : 0);
        BottomRow.Height = narrow ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(RightScroll, narrow ? 2 : 0);
        Grid.SetColumn(RightScroll, narrow ? 0 : 2);
    }

    /// <summary>表の見出しの列を、行の中身と同じ位置にそろえる(縦の棒と行の内側の余白の分)。</summary>
    private void AlignHeader()
    {
        if (Sensors.Visibility != Visibility.Visible || HeaderRow.Parent is not UIElement grid)
        {
            return;
        }
        for (var i = 0; i < Sensors.Items.Count; i++)
        {
            if (Sensors.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem item
                || Sensors.Items[i] is not SensorRow
                || FindChild<ContentPresenter>(item) is not { ActualWidth: > 0 } presenter)
            {
                continue;
            }
            var left = presenter.TranslatePoint(new Point(0, 0), grid).X;
            var right = ((FrameworkElement)grid).ActualWidth - left - presenter.ActualWidth;
            var margin = new Thickness(Math.Max(0, left), 0, Math.Max(0, right), 0);
            if (HeaderRow.Margin != margin)
            {
                HeaderRow.Margin = margin;
            }
            return;
        }
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T hit)
            {
                return hit;
            }
            if (FindChild<T>(child) is { } deeper)
            {
                return deeper;
            }
        }
        return null;
    }
}
