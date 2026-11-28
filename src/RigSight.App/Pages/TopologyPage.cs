// 構成図のページ。マザーボードを頂点に、CPU・GPU・メモリ(スロット)・ストレージ(ドライブ)・回っているファンを組織図の形で出す。
// 箱には型番と仕様、今の値と、基準を超えたときの印(注意・警告)を出す。箱を押すと、その区分の詳細ページへ移る。
// 箱は一覧・仕様・回っているファンの組が変わったときだけ作り直し、取得のたびには値の文字と色と印だけを更新する。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RigSight.App.Controls;
using RigSight.App.Pages.Dashboard;
using RigSight.App.Pages.Topology;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.Core.Alerts;
using RigSight.Core.Format;
using RigSight.Core.Model;

namespace RigSight.App.Pages;

public sealed class TopologyPage : UserControl, IPage
{
    /// <summary>箱1つぶんの、取得のたびに書き換える部品。</summary>
    private sealed class NodeView(Button button, string summary, Border badge, TextBlock badgeText)
    {
        public Button Button { get; } = button;
        public string Summary { get; } = summary;
        public Border Badge { get; } = badge;
        public TextBlock BadgeText { get; } = badgeText;
        public List<(TextBlock Text, TopoValue Value)> Values { get; } = [];
        /// <summary>代表センサーが未設定の値(「未設定」のボタンを出し、値は読まない)。</summary>
        public List<TopoValue> Unassigned { get; } = [];
    }

    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private readonly TreePanel _tree = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 24) };
    private readonly List<NodeView> _nodes = [];
    private string _fanStamp = "";
    private bool _dirty = true;
    private bool _visible;

    public TopologyPage(AppServices services, INavigator navigator)
    {
        _services = services;
        _navigator = navigator;
        Focusable = false;
        AutomationProperties.SetAutomationId(this, "Topology.Page");

        var title = Text("構成図", "Style.Text.Title");
        var export = new Button { Content = "画像で保存", HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetAutomationId(export, "Topology.Export");
        export.Click += (_, _) => ImageExport.SaveWithDialog(_tree, _services, "構成図", Window.GetWindow(this));

        var header = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        header.Children.Add(title);
        header.Children.Add(export);

        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
            Content = _tree,
        };
        AutomationProperties.SetAutomationId(_tree, "Topology.Tree");
        // 見えている幅に列の幅を合わせる(縦のスクロールバーの分を引く)
        scroll.SizeChanged += (_, e) => _tree.ViewportWidth = Math.Max(0, e.NewSize.Width - SystemParameters.VerticalScrollBarWidth - 4);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(scroll);
        Content = root;

        // 仕様(WMI)は起動の後で届く。届いたら作り直す
        services.StaticChanged += MarkDirty;
    }

    public void OnShown(object? arg)
    {
        _visible = true;
        var latest = _services.Hub.Latest;
        CheckFans(latest);
        Rebuild(latest);
        Update(latest);
    }

    public void OnHidden() => _visible = false;

    public void OnSample(SampleBatch batch)
    {
        CheckFans(batch);
        Rebuild(batch);
        Update(batch);
    }

    public void OnCatalogChanged() => MarkDirty();

    private void MarkDirty()
    {
        _dirty = true;
        if (_visible)
        {
            var latest = _services.Hub.Latest;
            Rebuild(latest);
            Update(latest);
        }
    }

    /// <summary>回っているファンの組が変わったら、次の更新で箱を作り直す(数が変わっても、取得のたびには作り直さない)。</summary>
    private void CheckFans(SampleBatch? batch)
    {
        if (TopologyModel.FanStamp(Fans(batch)) != _fanStamp)
        {
            _dirty = true;
        }
    }

    private IReadOnlyList<Core.Catalog.FanRow> Fans(SampleBatch? batch) => batch is null ? [] : _services.Catalog.Fans(batch.Values);

    /// <summary>箱を作り直す(センサーの一覧・仕様・回っているファンの組が変わったときだけ)。</summary>
    private void Rebuild(SampleBatch? batch)
    {
        if (!_dirty)
        {
            return;
        }
        _dirty = false;
        _nodes.Clear();
        _tree.Children.Clear();

        var fans = Fans(batch);
        _fanStamp = TopologyModel.FanStamp(fans);
        var model = TopologyModel.Build(_services.Static, _services.Catalog, fans);
        Add(model, column: -1, leaf: false, large: true);
        for (var i = 0; i < model.Children.Count; i++)
        {
            var group = model.Children[i];
            Add(group, i, leaf: false, large: false);
            foreach (var child in group.Children)
            {
                Add(child, i, leaf: true, large: false);
            }
        }
    }

    private void Add(TopoNode node, int column, bool leaf, bool large)
    {
        var button = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
        button.SetResourceReference(StyleProperty, "Style.Card.Button");
        AutomationProperties.SetAutomationId(button, "Topology." + node.Id);
        var summary = $"{node.Title} {node.Name}";
        AutomationProperties.SetName(button, summary);
        button.ToolTip = string.IsNullOrEmpty(node.Detail) ? node.Name : node.Name + "\n" + node.Detail;
        // 中の「未設定」のボタンの Click も上がってくるので、箱そのものが押されたときだけ移る
        button.Click += (sender, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, sender))
            {
                _navigator.Go(PageInfo.ForDevice(node.Device));
            }
        };

        // 題の行: 種類の名前と、基準を超えたときの印。印の高さは幅 0 の見えない写しで最初から取っておき、
        // 出し入れで箱の高さを変えない(幅は取らないので、印が無い間は題を切らない)
        var badgeText = new TextBlock { Text = "警告" };
        badgeText.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Shade");
        var badge = new Border { Child = badgeText, Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 0, 0) };
        badge.SetResourceReference(StyleProperty, "Style.Badge");
        AutomationProperties.SetAutomationId(badge, "Topology." + node.Id + ".Badge");
        var reserve = new Border { Child = new TextBlock { Text = "警告" }, Visibility = Visibility.Hidden, Width = 0 };
        reserve.SetResourceReference(StyleProperty, "Style.Badge");
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(reserve);
        var title = new SpacedText { Text = node.Title, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(SpacedText.FontFamilyProperty, "Font.Body");
        title.SetResourceReference(SpacedText.FontSizeProperty, "Type.Caption");
        title.SetResourceReference(SpacedText.ForegroundProperty, "Brush.Sub");
        head.Children.Add(title);
        Grid.SetColumn(badge, 1);
        head.Children.Add(badge);

        var view = new NodeView(button, summary, badge, badgeText);
        var panel = new StackPanel();
        panel.Children.Add(head);
        var name = Text(node.Name, large ? "Style.Text.Heading" : "Style.Text.Body");
        name.FontWeight = FontWeights.SemiBold;
        // 列が多いと幅が狭くなるので、型番は切らずに折り返す
        name.TextWrapping = TextWrapping.Wrap;
        name.Margin = new Thickness(0, 2, 0, 0);
        panel.Children.Add(name);
        if (node.Detail.Length > 0)
        {
            var detail = Text(node.Detail, "Style.Text.Caption");
            detail.TextWrapping = TextWrapping.Wrap;
            detail.Margin = new Thickness(0, 2, 0, 0);
            panel.Children.Add(detail);
        }
        var loading = _services.Hub.Statuses.Count == 0;
        foreach (var value in node.Values)
        {
            var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock? label = null;
            if (!value.HideLabel)
            {
                label = Text(value.Label, "Style.Text.Caption");
                label.VerticalAlignment = VerticalAlignment.Bottom;
                row.Children.Add(label);
            }
            var sizeKey = large ? "Type.Title" : "Type.Heading";
            var resolved = DashboardLogic.Resolve(value.Ref, _services.Catalog, loading);
            if (resolved is { State: RefState.Unassigned, Role: { } role } && RepresentativeMenu.Build(_services, role) is { } menu)
            {
                // 代表センサーが選ばれていない: 「未設定」を押すと、ダッシュボードと同じ選ぶメニューを開く
                var pick = new Button { Content = DashboardLogic.Unassigned, Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0), ContextMenu = menu, HorizontalAlignment = HorizontalAlignment.Right };
                pick.SetResourceReference(StyleProperty, "Style.Button.Link");
                pick.SetResourceReference(Control.FontSizeProperty, sizeKey);
                AutomationProperties.SetName(pick, $"{role.Label} {DashboardLogic.Unassigned}");
                AutomationProperties.SetAutomationId(pick, "Topology." + node.Id + ".Choose");
                pick.Click += (_, _) =>
                {
                    menu.PlacementTarget = pick;
                    menu.Placement = PlacementMode.Bottom;
                    menu.IsOpen = true;
                };
                Grid.SetColumn(pick, 1);
                row.Children.Add(pick);
                view.Unassigned.Add(value);
            }
            else
            {
                var text = Text(ValueFormat.NoValue, "Style.Text.Number");
                text.SetResourceReference(TextBlock.FontSizeProperty, sizeKey);
                // 狭い箱や大きい文字(ハイコントラスト)でも、ラベルと値がくっつかないように間を空ける
                text.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                view.Values.Add((text, value));
            }
            if (label is not null)
            {
                WrapWhenTight(row, label, (FrameworkElement)row.Children[^1]);
            }
            panel.Children.Add(row);
        }
        button.Content = panel;
        TreePanel.SetColumn(button, column);
        TreePanel.SetIsLeaf(button, leaf);
        _tree.Children.Add(button);
        _nodes.Add(view);
    }

    /// <summary>
    /// 狭い箱や大きい文字で、ラベルと値が 1 行に入らないときは、値をラベルの下の行に右寄せで回す(ラベルが「使月」のように途中で切れないように)。
    /// 値の幅は取得のたびに変わるので、値の大きさが変わった時も見直す。
    /// </summary>
    private static void WrapWhenTight(Grid row, TextBlock label, FrameworkElement value)
    {
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Check()
        {
            if (row.ActualWidth <= 0)
            {
                return;
            }
            var wrap = CardView.TextWidth(label) + value.DesiredSize.Width > row.ActualWidth + 0.5;
            Grid.SetRow(value, wrap ? 1 : 0);
            Grid.SetColumn(value, wrap ? 0 : 1);
            Grid.SetColumnSpan(value, wrap ? 2 : 1);
            value.HorizontalAlignment = HorizontalAlignment.Right;
        }
        row.SizeChanged += (_, _) => Check();
        value.SizeChanged += (_, _) => Check();
    }

    /// <summary>
    /// 値の文字と色と印だけを更新する。色と印は、有効なアラートのルールの基準(解除値以上は「注意」のアンバー、しきい値以上は「警告」の赤)。
    /// </summary>
    private void Update(SampleBatch? batch)
    {
        var catalog = _services.Catalog;
        foreach (var node in _nodes)
        {
            var spoken = node.Summary;
            var worst = AlertLevel.None;
            foreach (var (text, value) in node.Values)
            {
                var key = catalog.Resolve(value.Ref);
                var number = key is { } k ? batch?.Values.GetValueOrDefault(k) : null;
                var shown = ValueFormat.FormatWithUnit(value.Kind, number);
                if (text.Text != shown)
                {
                    text.Text = shown;
                }
                var level = key is { } alertKey ? _services.Alerts.LevelFor(alertKey, number) : AlertLevel.None;
                worst = level > worst ? level : worst;
                switch (level)
                {
                    case AlertLevel.Red:
                        text.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
                        break;
                    case AlertLevel.Amber:
                        text.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Warn");
                        break;
                    default:
                        text.ClearValue(TextBlock.ForegroundProperty);
                        break;
                }
                spoken += $"、{value.Label} {shown}";
            }
            foreach (var value in node.Unassigned)
            {
                spoken += $"、{value.Label} {DashboardLogic.Unassigned}";
            }
            if (TopologyModel.BadgeText(worst) is { } badge)
            {
                node.BadgeText.Text = badge;
                node.Badge.SetResourceReference(Border.BackgroundProperty, worst == AlertLevel.Red ? "Brush.Danger" : "Brush.Warn");
                // ハイコントラストでは注意・警告の地はアクセントの色(SkinManager)なので、文字はその上で読める色にする
                node.BadgeText.SetResourceReference(TextBlock.ForegroundProperty, TryFindResource("Skin.IsHighContrast") is true ? "Brush.AccentText" : "Brush.Shade");
                node.Badge.Visibility = Visibility.Visible;
                spoken += "、" + badge;
            }
            else if (node.Badge.Visibility != Visibility.Collapsed)
            {
                node.Badge.Visibility = Visibility.Collapsed;
            }
            AutomationProperties.SetName(node.Button, spoken);
        }
    }

    private static TextBlock Text(string text, string style)
    {
        var block = new TextBlock { Text = text };
        block.SetResourceReference(StyleProperty, style);
        return block;
    }
}
