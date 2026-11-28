// 編集モードの右の「カードの設定」のパネル(画面設計書 7.2)。編集用の写しのカード1枚を、その場で書き換える。
// 上限(大きい値 2・小さい値 6・系列 4 本と単位 2 種類)は SettingsValidator と SeriesRules の判定で、届いたら残りのチェックを無効にする。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.App.Themes;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Layout;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Dashboard;

internal sealed class EditPanel
{
    private enum Group { Big, Small, Series }

    /// <param name="LhmName">センサーの LHM の名前(役割は null)。「名前で探す」に使う。</param>
    private sealed record Choice(string Ref, string Label, SensorKind? Kind, bool IsList, string? LhmName = null);

    private readonly AppServices _s;
    private readonly DashboardCard _card;
    private readonly Action _changed;
    private readonly List<(CheckBox Box, Choice Choice, Group Group)> _boxes = [];
    private readonly List<(TextBlock Heading, List<CheckBox> Boxes)> _headings = [];
    private string _query = "";
    private TextBox? _filterBox;
    private readonly List<FrameworkElement> _graphOnly = [];
    private readonly RadioButton _graph;
    private readonly RadioButton _number;
    private readonly StackPanel _gauge = new();
    private string _gaugeStamp = "";

    public EditPanel(AppServices services, DashboardCard card, Action changed)
    {
        _s = services;
        _card = card;
        _changed = changed;

        var root = new StackPanel();
        root.Children.Add(Ui.Text("カードの設定", "Style.Text.Heading").At(bottom: 4));

        if (card.Kind == CardKind.Custom)
        {
            root.Children.Add(SectionTitle("名前"));
            var name = new TextBox { Text = card.Title ?? "", MaxLength = SettingsValidator.MaxCardTitleLength }.Id("Edit.Panel.Name");
            System.Windows.Automation.AutomationProperties.SetName(name, "名前");
            name.TextChanged += (_, _) =>
            {
                var old = _card.Title;
                _card.Title = name.Text;
                var ok = SettingsValidator.IsCardValid(_card);
                if (!ok)
                {
                    _card.Title = old;
                }
                MarkInvalid(name, !ok);
                _changed();
            };
            root.Children.Add(name);
        }

        var choices = Choices();

        root.Children.Add(SectionTitle("表示の形"));
        var formName = "form-" + card.Id;
        _graph = new RadioButton { Content = "グラフ付き", GroupName = formName, IsChecked = card.Form == CardForm.Graph }.At(right: 16);
        _number = new RadioButton { Content = "数字だけ", GroupName = formName, IsChecked = card.Form == CardForm.Number };
        _graph.Click += (_, _) => SetForm(CardForm.Graph);
        _number.Click += (_, _) => SetForm(CardForm.Number);
        var form = new StackPanel { Orientation = Orientation.Horizontal }.Id("Edit.Panel.Form");
        form.Children.Add(_graph);
        form.Children.Add(_number);
        root.Children.Add(form);

        // センサーが多いと一覧が長くなるので、名前で絞れるようにする(選んである値は絞っても出したまま)
        root.Children.Add(SectionTitle("値を名前で探す"));
        root.Children.Add(FilterBox());

        root.Children.Add(Section("大きく出す値(2つまで)", "Edit.Panel.Big", choices, Group.Big));
        // 範囲は大きく出す値の計器の物なので、そのすぐ下に置く(センサーの一覧が長くても見つかるように)
        _gauge.Id("Edit.Panel.Gauge");
        root.Children.Add(_gauge);
        root.Children.Add(Section("小さく出す値(6つまで)", "Edit.Panel.Small", choices, Group.Small));
        var series = Section("グラフの系列(4本まで)", "Edit.Panel.Series", choices, Group.Series);
        root.Children.Add(series);
        _graphOnly.Add(series);

        var range = new StackPanel();
        range.Children.Add(SectionTitle("表示範囲の既定"));
        range.Children.Add(RangeChips());
        range.Id("Edit.Panel.Range");
        root.Children.Add(range);
        _graphOnly.Add(range);

        Element = root;
        Refresh();
    }

    public string CardId => _card.Id;

    /// <summary>「値を名前で探す」に文字を入れる(撮影用)。</summary>
    internal void SetFilter(string text)
    {
        if (_filterBox is not null)
        {
            _filterBox.Text = text;
        }
    }

    public FrameworkElement Element { get; }

    /// <summary>チェックの有無と、上限・下限による無効を今のカードに合わせる。</summary>
    public void Refresh()
    {
        var seriesKinds = _card.Series.Select(KindOf).OfType<SensorKind>().ToList();
        foreach (var (box, choice, group) in _boxes)
        {
            var list = ListOf(group);
            var on = list.Contains(choice.Ref, StringComparer.Ordinal);
            box.IsChecked = on;
            box.IsEnabled = group switch
            {
                Group.Big => on ? list.Count > SettingsValidator.MinBig : list.Count < SettingsValidator.MaxBig,
                Group.Small => on || list.Count < SettingsValidator.MaxSmall,
                _ => on ? list.Count > SettingsValidator.MinSeries
                    : choice.Kind is { } k && SeriesRules.CanAdd(seriesKinds, k, SettingsValidator.MaxSeries) == SeriesAddResult.Ok,
            };
        }
        var graph = _card.Form == CardForm.Graph;
        _graph.IsChecked = graph;
        _number.IsChecked = !graph;
        _graph.IsEnabled = graph || _card.Big.Concat(_card.Small).Any(r => DashboardLogic.RoleOf(r) is not { IsList: true } && KindOf(r) is not null);
        foreach (var e in _graphOnly)
        {
            e.Visibility = graph ? Visibility.Visible : Visibility.Collapsed;
        }
        RebuildGauge();
        ApplyFilter();
    }

    /// <summary>「値を名前で探す」の入力欄(左に虫めがね、空のときは薄い字で「名前で探す」)。</summary>
    private Grid FilterBox()
    {
        var box = new TextBox { Padding = new Thickness(28, 0, 8, 0) }.Id("Edit.Panel.Filter");
        _filterBox = box;
        System.Windows.Automation.AutomationProperties.SetName(box, "値を名前で探す");
        var icon = new System.Windows.Shapes.Path
        {
            Width = 16, Height = 16, Stretch = System.Windows.Media.Stretch.Uniform, StrokeThickness = 1.6, IsHitTestVisible = false,
            Margin = new Thickness(10, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        };
        icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "Icon.Search");
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brush.Sub");
        // 薄い字の大きさは入力した文字と同じ(Type.Body)にする
        var hint = Ui.Text("名前で探す", "Style.Text.Caption").At(left: 34);
        hint.SetResourceReference(TextBlock.FontSizeProperty, "Type.Body");
        hint.IsHitTestVisible = false;
        box.TextChanged += (_, _) =>
        {
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _query = box.Text;
            ApplyFilter();
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape && box.Text.Length > 0)
            {
                e.Handled = true;
                box.Text = "";
            }
        };
        var grid = new Grid();
        grid.Children.Add(box);
        grid.Children.Add(icon);
        grid.Children.Add(hint);
        return grid;
    }

    /// <summary>名前に合う値と、選んである値だけを出す。見出しは、その下に出す値があるときだけ。</summary>
    private void ApplyFilter()
    {
        foreach (var (box, choice, _) in _boxes)
        {
            var visible = box.IsChecked == true || Detail.SensorFilter.Matches(_query, choice.Label, choice.LhmName);
            box.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach (var (heading, boxes) in _headings)
        {
            heading.Visibility = boxes.Any(b => b.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private List<string> ListOf(Group group) => group switch
    {
        Group.Big => _card.Big,
        Group.Small => _card.Small,
        _ => _card.Series,
    };

    private SensorKind? KindOf(string valueRef) =>
        DashboardLogic.RoleOf(valueRef)?.Kind ?? _s.Catalog.Find(new SensorKey(valueRef))?.Kind;

    private void SetForm(CardForm form)
    {
        DashboardLogic.SetForm(_card, form, KindOf);
        Refresh();
        _changed();
    }

    private static TextBlock SectionTitle(string text) => Ui.Text(text, "Style.Text.Caption").At(top: 16, bottom: 8);

    private static void MarkInvalid(Control control, bool invalid)
    {
        if (invalid)
        {
            control.SetResourceReference(Control.BorderBrushProperty, "Brush.Danger");
        }
        else
        {
            control.ClearValue(Control.BorderBrushProperty);
        }
    }

    /// <summary>選べる値: 区分のカードはその区分の役割とセンサー、自由なカードは全区分。今のカードにある値は一覧に無くても出す。</summary>
    private List<(string? Heading, List<Choice> Items)> Choices()
    {
        var catalog = _s.Catalog;
        var device = DashboardLogic.DeviceOf(_card.Kind);
        var devices = device is { } d ? [d] : Enum.GetValues<DeviceKind>();
        var groups = new List<(string?, List<Choice>)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dev in devices)
        {
            var items = new List<Choice>();
            foreach (var role in Roles.All.Where(r => r.Device == dev))
            {
                items.Add(new Choice(role.Id, role.Label, role.Kind, role.IsList));
            }
            var units = catalog.Units(dev).Count;
            foreach (var sensor in catalog.ByDevice(dev).Where(s => !s.Key.IsSynthetic))
            {
                var label = $"{catalog.DisplayName(sensor.Key)}({ValueFormat.KindLabel(sensor.Kind)})";
                if (units > 1)
                {
                    label += " " + sensor.HardwareName;
                }
                items.Add(new Choice(sensor.Key.Identifier, label, sensor.Kind, false, sensor.LhmName));
            }
            items.ForEach(i => seen.Add(i.Ref));
            groups.Add((device is null ? PageInfo.Title(PageInfo.ForDevice(dev)) : null, items));
        }
        var extra = _card.Big.Concat(_card.Small).Concat(_card.Series).Distinct(StringComparer.Ordinal).Where(seen.Add)
            .Select(r => new Choice(r, DashboardLogic.Resolve(r, catalog, loading: false).Label, KindOf(r), DashboardLogic.RoleOf(r) is { IsList: true }))
            .ToList();
        if (extra.Count > 0)
        {
            groups.Add((ValueFormat.NoValue, extra));
        }
        return groups;
    }

    private StackPanel Section(string title, string automationId, List<(string? Heading, List<Choice> Items)> choices, Group group)
    {
        var panel = new StackPanel().Id(automationId);
        panel.Children.Add(SectionTitle(title));
        foreach (var (heading, items) in choices)
        {
            var shown = items.Where(c => group != Group.Series || (!c.IsList && c.Kind is not null)).ToList();
            if (shown.Count == 0)
            {
                continue;
            }
            var boxes = new List<CheckBox>();
            if (heading is not null)
            {
                var headingText = Ui.Text(heading, "Style.Text.Table").At(top: 4, bottom: 4);
                panel.Children.Add(headingText);
                _headings.Add((headingText, boxes));
            }
            foreach (var choice in shown)
            {
                // 長い名前はパネルの右端で途中から消えるので「…」で切り、全部はツールチップで見せる
                var box = new CheckBox
                {
                    Content = new TextBlock { Text = choice.Label, TextTrimming = TextTrimming.CharacterEllipsis },
                    ToolTip = choice.Label,
                    Margin = new Thickness(0, 0, 0, 4),
                };
                System.Windows.Automation.AutomationProperties.SetName(box, choice.Label);
                box.Click += (_, _) => Toggle(group, choice.Ref, box.IsChecked == true);
                panel.Children.Add(box);
                _boxes.Add((box, choice, group));
                boxes.Add(box);
            }
        }
        return panel;
    }

    private void Toggle(Group group, string valueRef, bool on)
    {
        var list = ListOf(group);
        list.Remove(valueRef);
        if (on)
        {
            list.Add(valueRef);
        }
        Refresh();
        _changed();
    }

    private Border RangeChips()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var seconds in SettingsValidator.AllowedRangeSeconds)
        {
            var chip = new RadioButton
            {
                Content = seconds == 60 ? "60秒" : $"{seconds / 60}分",
                GroupName = "edit-range-" + _card.Id,
                IsChecked = _card.RangeSeconds == seconds,
            }.Styled("Style.Chip");
            chip.Click += (_, _) =>
            {
                _card.RangeSeconds = seconds;
                _changed();
            };
            panel.Children.Add(chip);
        }
        return new Border { Child = panel }.Styled("Style.ChipGroup");
    }

    /// <summary>計器盤・航空計器・グラスコックピットのときだけ、大きい値ごとの範囲(最小・最大)を出す(FR-60)。</summary>
    private void RebuildGauge()
    {
        var gaugeSkin = SkinManager.Current.Display != ValueDisplayKind.BigNumber;
        var refs = gaugeSkin ? _card.Big.Where(r => KindOf(r) is { } k && GaugeScale.Default(k) is not null).ToList() : [];
        var stamp = string.Join('|', refs);
        if (stamp == _gaugeStamp && _gauge.Children.Count > 0 == refs.Count > 0)
        {
            return;
        }
        _gaugeStamp = stamp;
        _gauge.Children.Clear();
        _gauge.Visibility = refs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (refs.Count == 0)
        {
            return;
        }
        _gauge.Children.Add(SectionTitle("値ごとの範囲(最小・最大)"));
        foreach (var r in refs)
        {
            var scale = GaugeScale.Default(KindOf(r)!.Value)!;
            var current = _card.GaugeRanges?.GetValueOrDefault(r);
            _gauge.Children.Add(Ui.Text(DashboardLogic.Resolve(r, _s.Catalog, loading: false).Label, "Style.Text.Table").At(bottom: 4));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var min = new TextBox { Width = 96, Text = Num(current?.Min ?? scale.Min) };
            var max = new TextBox { Width = 96, Text = Num(current?.Max ?? scale.Max) };
            System.Windows.Automation.AutomationProperties.SetName(min, "最小");
            System.Windows.Automation.AutomationProperties.SetName(max, "最大");
            void Apply()
            {
                var ok = double.TryParse(min.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo)
                    & double.TryParse(max.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var hi);
                var range = new GaugeRange { Min = lo, Max = hi };
                ok = ok && SettingsValidator.IsGaugeRangeValid(range);
                MarkInvalid(min, !ok);
                MarkInvalid(max, !ok);
                if (!ok)
                {
                    return;
                }
                _card.GaugeRanges ??= [];
                if (lo == scale.Min && hi == scale.Max)
                {
                    _card.GaugeRanges.Remove(r);
                }
                else
                {
                    _card.GaugeRanges[r] = range;
                }
                if (_card.GaugeRanges.Count == 0)
                {
                    _card.GaugeRanges = null;
                }
                _changed();
            }
            min.TextChanged += (_, _) => Apply();
            max.TextChanged += (_, _) => Apply();
            row.Children.Add(min);
            row.Children.Add(Ui.Text("〜", "Style.Text.Body").At(left: 8, right: 8));
            row.Children.Add(max);
            row.Children.Add(Ui.Text(ValueFormat.Unit(KindOf(r)!.Value), "Style.Text.Caption").At(left: 8));
            _gauge.Children.Add(row);
        }
    }

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
