// ダッシュボードのカード1枚(区分・自由・重いプロセス・電力量の目安)の見た目を組み、取得のたびに値とグラフだけを書き換える。
// 組み立ては一覧・スキン・設定が変わった時だけ(ページが作り直す)。値の更新は作った時に覚えた要素へ文字を入れるだけにする。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using RigSight.App.Controls;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.App.Themes;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Records;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Dashboard;

internal enum CardAction { Select, Up, Down, ToggleHidden, Delete }

/// <summary>カードを組むときにページから受け取る物。</summary>
internal sealed class CardHost
{
    public required AppServices Services { get; init; }
    public required bool Editing { get; init; }
    public string? SelectedId { get; init; }
    /// <summary>並べているカードの全部(上へ・下へが押せるかの判定に使う)。</summary>
    public required IReadOnlyList<DashboardCard> Cards { get; init; }
    /// <summary>カードごとの、画面の中だけで切り替えた表示範囲(秒)。</summary>
    public required Dictionary<string, int> Ranges { get; init; }
    public required Action<DashboardCard> Open { get; init; }
    public required Action<DashboardCard, CardAction> Act { get; init; }
}

internal sealed class CardView
{
    private const double ChartMinWidth = 300, ChartHeight = 170, Gap = 16;
    private const string LoadingText = "センサーを読み込んでいます";
    private static readonly int[] RangeChoices = [60, 300, 600];

    private readonly CardHost _host;
    private readonly AppServices _s;
    private readonly List<Action<SampleBatch?>> _updates = [];
    private readonly Dictionary<string, string> _seriesBrush = new(StringComparer.Ordinal);

    public CardView(DashboardCard card, CardHost host)
    {
        Card = card;
        _host = host;
        _s = host.Services;
        var state = DashboardLogic.StateOf(card, _s.Hub.Statuses, _s.Catalog, out var reason);
        var title = TitleOf(card);

        var content = new StackPanel();
        content.Children.Add(Header(card, title, state));
        content.Children.Add(Body(card, title, state, reason));
        Element = Frame(card, content);
    }

    public DashboardCard Card { get; }

    /// <summary>列に置く要素(カードと、選んでいるときの枠)。</summary>
    public FrameworkElement Element { get; }

    public void Update(SampleBatch? batch)
    {
        foreach (var update in _updates)
        {
            update(batch);
        }
    }

    public static string IdPart(string id) => id.Length == 0 ? id : char.ToUpperInvariant(id[0]) + id[1..];

    public static string TitleOf(DashboardCard card) => card.Kind switch
    {
        CardKind.Custom => card.Title ?? DashboardLogic.CustomDefaultTitle,
        CardKind.Processes => card.Title ?? "重いプロセス",
        CardKind.Energy => card.Title ?? "電力量の目安",
        _ => PageInfo.Title(PageInfo.ForDevice(DashboardLogic.DeviceOf(card.Kind) ?? DeviceKind.Cpu)),
    };

    // ---- 枠 ----

    private FrameworkElement Frame(DashboardCard card, StackPanel content)
    {
        var automationId = "Dash.Card" + IdPart(card.Id);
        FrameworkElement face;
        if (!_host.Editing && DashboardLogic.DeviceOf(card.Kind) is not null)
        {
            // 区分のカードは全体が押せる(詳細へ)。中のボタンの Click は上がってくるので、自分が押された時だけ移る
            var button = new Button { Content = content }.Styled("Style.Card.Button").Id(automationId);
            System.Windows.Automation.AutomationProperties.SetName(button, TitleOf(card));
            button.Click += (sender, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, sender))
                {
                    _host.Open(card);
                }
            };
            face = button;
        }
        else
        {
            var grid = new Grid();
            grid.Children.Add(new InnerShadow());
            grid.Children.Add(content);
            var border = new Border { Child = grid }.Styled("Style.Card").Id(automationId);
            if (_host.Editing)
            {
                border.MouseLeftButtonUp += (_, _) => _host.Act(card, CardAction.Select);
            }
            face = border;
        }
        face.Margin = new Thickness(0, 0, 0, Gap);
        if (_host.Editing && card.Hidden)
        {
            face.Opacity = 0.5;
        }
        if (!(_host.Editing && _host.SelectedId == card.Id))
        {
            return face;
        }
        var ring = new Border { BorderThickness = new Thickness(2), IsHitTestVisible = false, Margin = face.Margin };
        ring.SetResourceReference(Border.BorderBrushProperty, "Brush.Accent");
        ring.SetResourceReference(Border.CornerRadiusProperty, "Radius.Card");
        var wrap = new Grid();
        wrap.Children.Add(face);
        wrap.Children.Add(ring);
        return wrap;
    }

    private FrameworkElement EditBar(DashboardCard card)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var prefix = "Edit.Card" + IdPart(card.Id);
        var index = IndexOf(card);
        void Add(string text, string id, CardAction action, bool enabled = true)
        {
            var b = Ui.Button(text, prefix + "." + id, (_, _) => _host.Act(card, action), "Style.Button.Small").At(left: 4);
            b.IsEnabled = enabled;
            bar.Children.Add(b);
        }
        if (card.Kind is not (CardKind.Processes or CardKind.Energy))
        {
            Add("設定", "Settings", CardAction.Select);
        }
        Add("上へ", "Up", CardAction.Up, index >= 0 && DashboardLogic.MoveTarget(_host.Cards, index, -1) >= 0);
        Add("下へ", "Down", CardAction.Down, index >= 0 && DashboardLogic.MoveTarget(_host.Cards, index, 1) >= 0);
        Add(card.Hidden ? "表示する" : "隠す", "Hide", CardAction.ToggleHidden);
        if (DashboardLogic.IsDeletable(card))
        {
            Add("消す", "Delete", CardAction.Delete);
        }
        return bar;
    }

    private int IndexOf(DashboardCard card)
    {
        for (var i = 0; i < _host.Cards.Count; i++)
        {
            if (ReferenceEquals(_host.Cards[i], card))
            {
                return i;
            }
        }
        return -1;
    }

    private FrameworkElement Header(DashboardCard card, string title, CardState state)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
        var heading = Ui.SpacedHeading(title);
        DockPanel.SetDock(heading, Dock.Left);
        left.Children.Add(heading);
        if (ModelOf(card) is { Length: > 0 } model)
        {
            var caption = Ui.Text(model, "Style.Text.Caption").At(left: 8);
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            caption.ToolTip = model;
            left.Children.Add(caption);
        }
        grid.Children.Add(left);
        if (_host.Editing)
        {
            // 編集モードでは、範囲の切り替えの代わりにカードごとのボタンを題の右に置く(題は詰める)
            var bar = EditBar(card);
            Grid.SetColumn(bar, 1);
            bar.Margin = new Thickness(8, 0, 0, 0);
            grid.Children.Add(bar);
        }
        else if (card.Form == CardForm.Graph && card.Kind is not (CardKind.Processes or CardKind.Energy)
            && state is CardState.Normal or CardState.Loading)
        {
            var chips = RangeChips(card);
            Grid.SetColumn(chips, 1);
            chips.Margin = new Thickness(12, 0, 0, 0);
            grid.Children.Add(chips);
        }
        return grid;
    }

    /// <summary>型番(仕様の名前)。読み終わる前は LHM のハードウェアの名前。</summary>
    private string? ModelOf(DashboardCard card)
    {
        var info = _s.Static;
        switch (card.Kind)
        {
            case CardKind.Cpu:
                return info.Cpus.FirstOrDefault()?.Name ?? _s.Catalog.Units(DeviceKind.Cpu).FirstOrDefault()?.Name;
            case CardKind.Gpu:
                var primary = _s.Catalog.Units(DeviceKind.Gpu).FirstOrDefault(u => u.HardwareIdentifier == _s.Catalog.PrimaryGpuHardwareId);
                return info.Gpus.FirstOrDefault(g => g.Name == primary?.Name)?.Name ?? primary?.Name ?? info.Gpus.FirstOrDefault()?.Name;
            case CardKind.Motherboard:
                return info.Board is { } b ? $"{b.Manufacturer} {b.Product}".Trim() : null;
            default:
                return null;
        }
    }

    private Border RangeChips(DashboardCard card)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var current = _host.Ranges.GetValueOrDefault(card.Id, card.RangeSeconds);
        foreach (var seconds in RangeChoices)
        {
            var chip = new RadioButton
            {
                Content = seconds == 60 ? "60秒" : $"{seconds / 60}分",
                GroupName = "range-" + card.Id,
                IsChecked = seconds == current,
            }.Styled("Style.Chip").Id($"Dash.Card{IdPart(card.Id)}.Range{seconds}");
            chip.Checked += (_, _) =>
            {
                _host.Ranges[card.Id] = seconds;
                Update(_s.Hub.Latest);
            };
            panel.Children.Add(chip);
        }
        return new Border { Child = panel }.Styled("Style.ChipGroup");
    }

    // ---- 中身 ----

    private FrameworkElement Body(DashboardCard card, string title, CardState state, string? reason)
    {
        switch (state)
        {
            case CardState.Failed:
            {
                var p = new StackPanel();
                p.Children.Add(Wrap(Ui.Text(DashboardLogic.FailedPrefix + reason)));
                p.Children.Add(Ui.Button("再スキャン", "Dash.Card" + IdPart(card.Id) + ".Rescan", (_, _) => _s.Rescan(), "Style.Button.Small")
                    .At(top: 12).Left());
                return p;
            }
            case CardState.NoSensorsInDevice:
                return Wrap(Ui.Text(DashboardLogic.NoSensorsInDevice, "Style.Text.Caption"));
            case CardState.AllMissing:
            {
                var p = new StackPanel();
                p.Children.Add(Wrap(Ui.Text(DashboardLogic.CardSensorsMissing)));
                if (!_host.Editing)
                {
                    p.Children.Add(Ui.Button("設定", "Dash.Card" + IdPart(card.Id) + ".Settings", (_, _) => _host.Act(card, CardAction.Select), "Style.Button.Small")
                        .At(top: 12).Left());
                }
                return p;
            }
        }
        var loading = state == CardState.Loading;
        var shortTitle = DashboardLogic.DeviceOf(card.Kind) is null ? null : title;
        return card.Kind switch
        {
            CardKind.Processes => ProcessesBody(),
            CardKind.Energy => EnergyBody(),
            _ when card.Form == CardForm.Graph => GraphBody(card, shortTitle, loading),
            _ => NumberBody(card, shortTitle, loading),
        };
    }

    private static TextBlock Wrap(TextBlock t)
    {
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    private ValueRef Ref(string valueRef, bool loading) => DashboardLogic.Resolve(valueRef, _s.Catalog, loading);

    private FrameworkElement GraphBody(DashboardCard card, string? shortTitle, bool loading)
    {
        var values = new StackPanel();
        // グラフにも出す値は、数字の色をグラフの線の色にそろえる
        var lines = Lines(card, loading);
        foreach (var l in lines)
        {
            _seriesBrush.TryAdd(l.Ref.Ref, l.BrushKey);
        }
        values.Children.Add(Bigs(card, shortTitle, loading, firstLarge: true));
        var smalls = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var r in card.Small)
        {
            smalls.Children.Add(SmallCell(Ref(r, loading), shortTitle).At(bottom: 4));
        }
        AddFpsRow(card, smalls);
        values.Children.Add(smalls);

        var chart = Chart(card, lines, loading);
        var grid = new Grid();
        // スキンが変わるとページがカードを作り直すので、幅は作る時に決めてよい
        var valueColumn = new ColumnDefinition { Width = new GridLength(Ui.ValueColumnWidth()) };
        grid.ColumnDefinitions.Add(valueColumn);
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(values);
        grid.Children.Add(chart);

        // カードが狭いときは、値の列をグラフの上に回す(グラフの最小幅 300 を守る)
        void Place(double width)
        {
            var column = valueColumn.Width.Value;
            var stacked = width > 0 && width < column + Gap + ChartMinWidth;
            Grid.SetColumnSpan(values, stacked ? 2 : 1);
            Grid.SetRow(chart, stacked ? 1 : 0);
            Grid.SetColumn(chart, stacked ? 0 : 1);
            Grid.SetColumnSpan(chart, stacked ? 2 : 1);
            chart.Margin = stacked ? new Thickness(0, 12, 0, 0) : new Thickness(Gap, 0, 0, 0);
        }
        Place(0);
        grid.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                Place(e.NewSize.Width);
            }
        };
        return grid;
    }

    private FrameworkElement NumberBody(DashboardCard card, string? shortTitle, bool loading)
    {
        var body = new StackPanel();
        body.Children.Add(Bigs(card, shortTitle, loading, firstLarge: false));
        if (card.Small.Count == 0)
        {
            AddFpsRow(card, body);
            return body;
        }
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        int row = 0, col = 0;
        foreach (var r in card.Small.Select(r => Ref(r, loading)))
        {
            // 一覧の値は格子の1行を使い切る
            if (r.IsList && col != 0)
            {
                row++;
                col = 0;
            }
            if (grid.RowDefinitions.Count <= row)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            var cell = SmallCell(r, shortTitle).At(bottom: 8);
            // 棒の付いた欄(メモリの使用率)と同じ行の欄は、上にそろえる(中央だと1行ぶん下がって見える)
            cell.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col * 2);
            Grid.SetColumnSpan(cell, r.IsList ? 3 : 1);
            grid.Children.Add(cell);
            if (r.IsList || ++col == 2)
            {
                col = 0;
                row++;
            }
        }
        body.Children.Add(grid);
        AddFpsRow(card, body);
        return body;
    }

    /// <summary>GPU のカードには、FPS を測れる時だけ「FPS」の行を足す(値がある時だけ見える)。</summary>
    private void AddFpsRow(DashboardCard card, Panel target)
    {
        if (card.Kind == CardKind.Gpu && _s.Fps is not null)
        {
            target.Children.Add(FpsRow.Build(_s, _updates));
        }
    }

    private StackPanel Bigs(DashboardCard card, string? shortTitle, bool loading, bool firstLarge)
    {
        // 部品の右を空け、その分だけ列の右へはみ出させる。計器は 8 px(2つが値の列の幅にちょうど並ぶ)、数字は 16 px
        var numbers = SkinManager.Current.Display == ValueDisplayKind.BigNumber;
        var gap = numbers ? Gap : 8;
        var outer = new StackPanel();
        WrapPanel? panel = null;
        var first = true;
        foreach (var r in card.Big.Select(r => Ref(r, loading)))
        {
            var element = BigValue(card, r, shortTitle, firstLarge && first);
            first = false;
            if (r.IsList)
            {
                // 一覧(ドライブの表・ファン)はカードの幅いっぱいに広げる(WrapPanel の中だと中身の幅に縮む)
                outer.Children.Add(element.At(bottom: 8));
                panel = null;
                continue;
            }
            if (panel is null)
            {
                // 大きい数字は必ず縦に積む(値が「—」で幅が縮んでも横に並ばないように)。計器は横に並べる
                panel = new WrapPanel
                {
                    Margin = new Thickness(0, 0, -gap, 0),
                    Orientation = numbers ? Orientation.Vertical : Orientation.Horizontal,
                };
                outer.Children.Add(panel);
            }
            panel.Children.Add(element.At(right: gap, bottom: 8));
        }
        return outer;
    }

    // ---- 値1つ ----

    private static string BrushFor(SensorKind? kind) => kind switch
    {
        SensorKind.Temperature => "Brush.Temp",
        SensorKind.Load => "Brush.Load",
        _ => "Brush.Text",
    };

    private FrameworkElement BigValue(DashboardCard card, ValueRef r, string? shortTitle, bool large)
    {
        var label = DashboardLogic.ShortLabel(r.Label, shortTitle);
        if (r.IsList)
        {
            return ListValue(r, label);
        }
        if (r.State == RefState.Unassigned)
        {
            return Unassigned(r, label, large ? "Type.Big" : "Type.Heading");
        }
        var kind = r.Kind ?? SensorKind.Other;
        var tape = SkinManager.Current.Display == ValueDisplayKind.Tape;
        var brushKey = _seriesBrush.GetValueOrDefault(r.Ref) ?? BrushFor(r.Kind);
        var display = new ValueDisplay
        {
            Label = label,
            Large = large,
            BrushKey = brushKey,
            Gauge = Gauges.For(_s, r.Key, kind, card.GaugeRanges?.GetValueOrDefault(r.Ref)),
            DialCaption = DashboardLogic.DialCaption(kind, r.Device, tape),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        _updates.Add(b =>
        {
            var (text, unit, value) = Read(r, b);
            // 値が無いときは「—」だけを補助の色で出す(温度・使用率の色の太い横線が、凡例の線に見えないように。単位も付けない)
            var none = text == ValueFormat.NoValue;
            display.ValueText = text;
            display.Unit = none ? "" : unit;
            display.BrushKey = none ? "Brush.Sub" : brushKey;
            display.Value = value;
        });
        AttachChooser(display, r);
        return display;
    }

    /// <summary>値の文字・単位・針の位置。VRAM とメモリの使用量は「使用量 / 総量」。</summary>
    private (string Text, string Unit, double? Value) Read(ValueRef r, SampleBatch? b)
    {
        var kind = r.Kind ?? SensorKind.Other;
        var role = Roles.IsRoleId(r.Ref) ? r.Ref : null;
        if (role is RoleIds.GpuVramUsed or RoleIds.MemoryUsed)
        {
            if (r.State != RefState.Ok || b is null)
            {
                return (ValueFormat.NoValue, "GB", null);
            }
            return role == RoleIds.GpuVramUsed
                ? (DashboardLogic.VramText(_s.Value(RoleIds.GpuVramUsed, b), _s.Value(RoleIds.GpuVramTotal, b)), "GB", null)
                : (DashboardLogic.MemoryText(_s.Value(RoleIds.MemoryUsed, b), _s.Value(RoleIds.MemoryAvailable, b)), "GB", null);
        }
        if (r.State != RefState.Ok || r.Key is not { } key || b is null)
        {
            return (ValueFormat.NoValue, ValueFormat.Unit(kind), null);
        }
        var v = b.Values.GetValueOrDefault(key);
        var (text, unit) = ValueFormat.Split(kind, v);
        return (text, unit.Length > 0 ? unit : ValueFormat.Unit(kind), v);
    }

    private FrameworkElement SmallCell(ValueRef r, string? shortTitle)
    {
        var label = DashboardLogic.ShortLabel(r.Label, shortTitle);
        if (r.IsList)
        {
            return ListValue(r, label);
        }
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var caption = Ui.Text(label, "Style.Text.Caption");
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        grid.Children.Add(caption);
        if (r.State == RefState.Unassigned)
        {
            var pick = UnassignedButton(r);
            Grid.SetColumn(pick, 1);
            grid.Children.Add(pick);
            return grid;
        }
        var value = Ui.Number("Type.Table").At(left: 8);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
        ProgressBar? bar = null;
        if (r.Ref == RoleIds.MemoryLoad)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            bar = new ProgressBar { Margin = new Thickness(0, 4, 0, 0) }.Styled("Style.Bar");
            Grid.SetRow(bar, 1);
            Grid.SetColumnSpan(bar, 2);
            grid.Children.Add(bar);
        }
        _updates.Add(b =>
        {
            var (text, unit, v) = Read(r, b);
            value.Text = text == ValueFormat.NoValue || unit.Length == 0 ? text : text + " " + unit;
            if (bar is not null)
            {
                bar.Value = v is { } x && double.IsFinite(x) ? x : 0;
                bar.Visibility = v is { } y && double.IsFinite(y) ? Visibility.Visible : Visibility.Hidden;
            }
        });
        AttachChooser(grid, r);
        return grid;
    }

    private FrameworkElement Unassigned(ValueRef r, string label, string sizeKey)
    {
        var p = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        p.Children.Add(Ui.Text(label, "Style.Text.Caption"));
        var button = UnassignedButton(r);
        button.SetResourceReference(Control.FontSizeProperty, sizeKey);
        p.Children.Add(button);
        return p;
    }

    /// <summary>「未設定」。押すと、その区分の同じ種類のセンサーから代表を選ぶメニューを開く(右クリックと同じ)。</summary>
    private Button UnassignedButton(ValueRef r)
    {
        var button = new Button { Content = DashboardLogic.Unassigned, Padding = new Thickness(0) }.Styled("Style.Button.Link");
        System.Windows.Automation.AutomationProperties.SetName(button, $"{r.Label} {DashboardLogic.Unassigned}");
        AttachChooser(button, r);
        button.Click += (_, _) =>
        {
            if (button.ContextMenu is { } menu)
            {
                menu.PlacementTarget = button;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
            }
        };
        return button;
    }

    /// <summary>役割の値に、代表センサーを選ぶ右クリックのメニューを付ける。</summary>
    private void AttachChooser(FrameworkElement target, ValueRef r)
    {
        if (r.Role is not { IsList: false, Synthetic: false } role || !Roles.IsRoleId(r.Ref))
        {
            return;
        }
        if (RepresentativeMenu.Build(_s, role) is { } menu)
        {
            target.ContextMenu = menu;
        }
    }

    // ---- 一覧の値(ドライブ・ファン) ----

    private FrameworkElement ListValue(ValueRef r, string label)
    {
        if (r.Role?.Id == RoleIds.StorageDrives)
        {
            return Drives();
        }
        var panel = new StackPanel();
        panel.Children.Add(Ui.Text(label, "Style.Text.Caption").At(bottom: 4));
        var empty = Ui.Number("Type.Table", ValueFormat.NoValue);
        panel.Children.Add(empty);
        var rows = new List<(SensorKey Key, FrameworkElement Row, TextBlock Value)>();
        foreach (var fan in _s.Catalog.ByDevice(DeviceKind.Motherboard).Where(s => s.Kind == SensorKind.Fan && !s.Key.IsSynthetic))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = Ui.Text(_s.Catalog.DisplayName(fan.Key), "Style.Text.Table");
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(name);
            var value = Ui.Number("Type.Table").At(left: 8);
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            row.Visibility = Visibility.Collapsed;
            panel.Children.Add(row);
            rows.Add((fan.Key, row, value));
        }
        _updates.Add(b =>
        {
            var fans = b is null || r.State != RefState.Ok ? [] : _s.Catalog.Fans(b.Values);
            foreach (var (key, row, value) in rows)
            {
                var hit = fans.FirstOrDefault(f => f.Key == key);
                row.Visibility = hit is null ? Visibility.Collapsed : Visibility.Visible;
                if (hit is not null)
                {
                    value.Text = ValueFormat.FormatWithUnit(SensorKind.Fan, hit.Rpm);
                }
            }
            empty.Visibility = fans.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        });
        return panel;
    }

    private FrameworkElement Drives()
    {
        var units = _s.Catalog.Units(DeviceKind.Storage);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < 3; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string[] heads = ["ドライブ", "温度", "使用率", "健康状態"];
        for (var c = 0; c < heads.Length; c++)
        {
            var h = Ui.Text(heads[c], "Style.Text.Caption").At(left: c == 0 ? 0 : 12, bottom: 4);
            if (c > 0)
            {
                h.HorizontalAlignment = HorizontalAlignment.Right;
            }
            Grid.SetColumn(h, c);
            grid.Children.Add(h);
        }
        var cells = new List<(string Id, TextBlock Temp, TextBlock Used, TextBlock Health)>();
        var names = new List<(TextBlock Name, TextBlock[] Cells, int Row)>();
        foreach (var u in units)
        {
            // 1 台に 2 行を取る。2 行目は、名前が入りきらない時に値を回す行(ふだんは空で高さ 0)
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = Ui.Text(u.Name, "Style.Text.Table").At(bottom: 4);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.ToolTip = u.Name;
            Grid.SetRow(name, row);
            grid.Children.Add(name);
            TextBlock Cell(int c)
            {
                var t = Ui.Number("Type.Table", ValueFormat.NoValue).At(left: 12, bottom: 4);
                t.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetRow(t, row);
                Grid.SetColumn(t, c);
                grid.Children.Add(t);
                return t;
            }
            var (temp, used, health) = (Cell(1), Cell(2), Cell(3));
            cells.Add((u.HardwareIdentifier, temp, used, health));
            names.Add((name, [temp, used, health], row));
        }
        // カードの幅が変わった時と、値の文字の幅が変わった時(「—」から実値へ。値の列は中身の幅なので名前の列の幅が変わる)に見直す
        grid.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                PlaceDriveNames(grid, names);
            }
        };
        foreach (var cell in names.SelectMany(n => n.Cells))
        {
            cell.SizeChanged += (_, e) =>
            {
                if (e.WidthChanged)
                {
                    PlaceDriveNames(grid, names);
                }
            };
        }
        if (units.Count == 0)
        {
            // 読み込み前・台が無いときは、見出しの下に「—」を1行出す
            var none = Ui.Number("Type.Table", ValueFormat.NoValue);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(none, 1);
            grid.Children.Add(none);
        }
        _updates.Add(b =>
        {
            var rows = b is null ? [] : _s.Catalog.Drives(b.Values);
            foreach (var (id, temp, used, health) in cells)
            {
                var d = rows.FirstOrDefault(x => x.HardwareIdentifier == id);
                temp.Text = ValueFormat.FormatWithUnit(SensorKind.Temperature, d?.TemperatureC);
                used.Text = ValueFormat.FormatWithUnit(SensorKind.Load, d?.UsedSpacePct);
                health.Text = d is null ? ValueFormat.NoValue : DashboardLogic.DriveHealth(d);
            }
        });
        return grid;
    }

    /// <summary>
    /// ドライブの表: 名前が 1 つでも名前の列に入りきらないときは、どの台も名前を 1 行使い、値をその下の行に回す(「Exam…」と切らない)。
    /// 名前の列の幅は値の列だけで決まる(名前は * の列か、全部の列にまたがる)ので、切り替えても揺れない。返り値は回したかどうか。
    /// </summary>
    internal static bool PlaceDriveNames(Grid grid, IReadOnlyList<(TextBlock Name, TextBlock[] Cells, int Row)> names)
    {
        var room = grid.ColumnDefinitions[0].ActualWidth;
        var stacked = names.Any(n => TextWidth(n.Name) > room + 0.5);
        foreach (var (name, cells, first) in names)
        {
            Grid.SetColumnSpan(name, stacked ? grid.ColumnDefinitions.Count : 1);
            foreach (var cell in cells)
            {
                Grid.SetRow(cell, stacked ? first + 1 : first);
            }
        }
        return stacked;
    }

    /// <summary>名前を切らずに出したときの幅(配置を乱さないよう、要素を測り直さずに文字だけを組む)。</summary>
    internal static double TextWidth(TextBlock t) =>
        new FormattedText(t.Text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, t.Foreground,
            VisualTreeHelper.GetDpi(t).PixelsPerDip).WidthIncludingTrailingWhitespace;

    // ---- グラフ ----

    private sealed record Line(ValueRef Ref, SensorKind Kind, string BrushKey, string ThicknessKey, double[]? Dash, bool Emphasis, int Axis);

    /// <summary>系列の線の色と形。温度の1本目は Temp・実線、使用率の1本目は Load・破線、ほかは Series3 から順に。</summary>
    private List<Line> Lines(DashboardCard card, bool loading)
    {
        var lines = new List<Line>();
        var units = new List<string>();
        bool tempUsed = false, loadUsed = false;
        var next = 3;
        foreach (var r in card.Series.Select(r => Ref(r, loading)))
        {
            if (r.Kind is not { } kind || r.IsList)
            {
                continue;
            }
            var unit = ValueFormat.Unit(kind);
            if (!units.Contains(unit))
            {
                units.Add(unit);
            }
            var percent = kind is SensorKind.Load or SensorKind.Control or SensorKind.Level;
            string brush;
            if (kind == SensorKind.Temperature && !tempUsed)
            {
                (brush, tempUsed) = ("Brush.Temp", true);
            }
            else if (percent && !loadUsed)
            {
                (brush, loadUsed) = ("Brush.Load", true);
            }
            else
            {
                brush = $"Brush.Series{Math.Min(next++, 8)}";
            }
            var temperature = kind == SensorKind.Temperature;
            lines.Add(new Line(r, kind, brush, temperature ? "Line.Temp" : percent ? "Line.Load" : "Line.Series",
                percent ? [5, 4] : null, temperature, Math.Min(units.IndexOf(unit), 1)));
        }
        return lines;
    }

    private FrameworkElement Chart(DashboardCard card, List<Line> lines, bool loading)
    {
        var chart = new LineChart
        {
            MinHeight = ChartHeight,
            MinWidth = ChartMinWidth,
            // 読み込み前は「センサーが無い」と言わない(詳細ページの読み込み中と同じ文)
            EmptyText = loading ? LoadingText : "グラフに出せるセンサーがありません",
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(chart, "Dash.Card" + IdPart(card.Id) + ".Chart");
        _updates.Add(b =>
        {
            var seconds = _host.Ranges.GetValueOrDefault(card.Id, card.RangeSeconds);
            var end = b?.UtcAt ?? _s.Clock.UtcNow;
            var series = new List<ChartSeries>();
            foreach (var l in lines)
            {
                if (l.Ref.State != RefState.Ok || l.Ref.Key is not { } key)
                {
                    continue;
                }
                var points = _s.Ring.Snapshot(key, seconds);
                var percent = l.Kind is SensorKind.Load or SensorKind.Control or SensorKind.Level;
                var throughput = l.Kind == SensorKind.Throughput;
                series.Add(new ChartSeries
                {
                    Name = l.Ref.Label,
                    Unit = throughput ? "" : ValueFormat.Unit(l.Kind),
                    Times = [.. points.Select(p => p.UtcAt)],
                    Values = [.. points.Select(p => p.Value ?? double.NaN)],
                    BrushKey = l.BrushKey,
                    ThicknessKey = l.ThicknessKey,
                    Dash = l.Dash,
                    Axis = l.Axis,
                    Range = percent ? (0, 100) : null,
                    Emphasis = l.Emphasis,
                    Format = throughput ? v => ValueFormat.FormatWithUnit(SensorKind.Throughput, v) : v => ValueFormat.Format(l.Kind, v),
                });
            }
            chart.SetData(series, end.AddSeconds(-seconds), end);
        });

        var legend = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var l in lines)
        {
            var sample = new System.Windows.Shapes.Line { X1 = 0, X2 = 18, Y1 = 3, Y2 = 3, Width = 18, Height = 6, VerticalAlignment = VerticalAlignment.Center };
            sample.SetResourceReference(Shape.StrokeProperty, l.BrushKey);
            sample.SetResourceReference(Shape.StrokeThicknessProperty, l.ThicknessKey);
            if (l.Dash is not null)
            {
                // 見本の線は太さ 1.5 前後なので、5 4 をおおよその長さで描く
                sample.StrokeDashArray = [3.3, 2.7];
            }
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0) };
            item.Children.Add(sample);
            item.Children.Add(Ui.Text(l.Ref.Label, "Style.Text.Caption").At(left: 8));
            legend.Children.Add(item);
        }

        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.Children.Add(chart);
        Grid.SetRow(legend, 1);
        panel.Children.Add(legend);
        return panel;
    }

    // ---- 重いプロセス・電力量の目安 ----

    private FrameworkElement ProcessesBody()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var cpu = ProcessList(grid, 0, "CPU 使用率");
        var memory = ProcessList(grid, 2, "メモリ");
        _updates.Add(_ =>
        {
            var usage = _s.ProcessesAvailable ? _s.ProcessUsage : ProcessUsageEmpty;
            Fill(cpu, usage.TopCpu, v => ValueFormat.FormatWithUnit(SensorKind.Load, v));
            Fill(memory, usage.TopMemory, DashboardLogic.ProcessMemory);
        });
        return grid;
    }

    private static readonly Core.Watch.ProcessUsageResult ProcessUsageEmpty = Core.Watch.ProcessUsageResult.Empty;

    private static List<(TextBlock Name, TextBlock Value)> ProcessList(Grid grid, int column, string heading)
    {
        var panel = new StackPanel();
        panel.Children.Add(Ui.Text(heading, "Style.Text.Caption").At(bottom: 4));
        var rows = new List<(TextBlock, TextBlock)>();
        for (var i = 0; i < Core.Watch.ProcessUsage.DefaultTop; i++)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = Ui.Text("", "Style.Text.Table");
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var value = Ui.Number("Type.Table").At(left: 8);
            Grid.SetColumn(value, 1);
            row.Children.Add(name);
            row.Children.Add(value);
            panel.Children.Add(row);
            rows.Add((name, value));
        }
        Grid.SetColumn(panel, column);
        grid.Children.Add(panel);
        return rows;
    }

    private static void Fill(List<(TextBlock Name, TextBlock Value)> rows, IReadOnlyList<Core.Watch.ProcessUsageRow> data, Func<double, string> format)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            var (name, value) = rows[i];
            if (i < data.Count)
            {
                name.Text = data[i].Name;
                value.Text = format(data[i].Value);
            }
            else
            {
                name.Text = i == 0 && data.Count == 0 ? ValueFormat.NoValue : "";
                value.Text = "";
            }
        }
    }

    private FrameworkElement EnergyBody()
    {
        var priced = _s.Settings.Energy.PricePerKwh is not null;
        var grid = new Grid();
        // 値の列は中身の幅(Auto)。等分(*)だと文字を大きくした時に右寄せの値が左の列にはみ出して重なる
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var columns = priced ? 4 : 3;
        for (var i = 0; i < columns; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        for (var i = 0; i < 4; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        string[] heads = priced ? ["CPU", "GPU", "合計", "金額"] : ["CPU", "GPU", "合計"];
        for (var c = 0; c < heads.Length; c++)
        {
            var h = Ui.Text(heads[c], "Style.Text.Caption").At(left: 12, bottom: 4);
            h.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(h, c + 1);
            grid.Children.Add(h);
        }
        TextBlock[] Row(int row, string label)
        {
            var l = Ui.Text(label, "Style.Text.Table").At(bottom: 4);
            Grid.SetRow(l, row);
            grid.Children.Add(l);
            var cells = new TextBlock[heads.Length];
            for (var c = 0; c < heads.Length; c++)
            {
                var t = Ui.Number("Type.Table", ValueFormat.NoValue).At(left: 12, bottom: 4);
                t.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetRow(t, row);
                Grid.SetColumn(t, c + 1);
                grid.Children.Add(t);
                cells[c] = t;
            }
            return cells;
        }
        var today = Row(1, "今日");
        var month = Row(2, "今月");
        var note = Ui.Text(DashboardLogic.EnergyNote, "Style.Text.Small").At(top: 8);
        Grid.SetRow(note, 3);
        Grid.SetColumnSpan(note, heads.Length + 1);
        grid.Children.Add(note);

        _updates.Add(_ =>
        {
            var cpuOn = _s.Catalog.Resolve(RoleIds.CpuPower) is not null;
            var gpuOn = _s.Catalog.Resolve(RoleIds.GpuPower) is not null;
            var price = _s.Settings.Energy.PricePerKwh;
            void Put(TextBlock[] cells, EnergyTotals t)
            {
                double? cpu = cpuOn ? t.CpuKwh : null;
                double? gpu = gpuOn ? t.GpuKwh : null;
                double? total = cpuOn || gpuOn ? (cpu ?? 0) + (gpu ?? 0) : null;
                cells[0].Text = DashboardLogic.Kwh(cpu);
                cells[1].Text = DashboardLogic.Kwh(gpu);
                cells[2].Text = total is null ? ValueFormat.NoValue : DashboardLogic.Kwh(total) + " kWh";
                if (cells.Length > 3)
                {
                    cells[3].Text = DashboardLogic.Yen(total is { } k ? EnergyMeter.Cost(k, price) : null);
                }
            }
            Put(today, _s.Energy.Today());
            Put(month, _s.Energy.ThisMonth());
        });
        return grid;
    }
}

internal static class LayoutExtensions
{
    public static T Left<T>(this T e) where T : FrameworkElement
    {
        e.HorizontalAlignment = HorizontalAlignment.Left;
        return e;
    }
}
