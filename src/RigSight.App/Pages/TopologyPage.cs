// 構成図のページ。マザーボードを頂点に、CPU・GPU・メモリ(スロット)・ストレージ(ドライブ)を組織図の形で出す。
// 箱には型番と仕様、今の値を出す。箱を押すと、その区分の詳細ページへ移る。値は取得のたびに文字だけ更新する。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using RigSight.App.Pages.Topology;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.Core.Alerts;
using RigSight.Core.Format;
using RigSight.Core.Model;

namespace RigSight.App.Pages;

public sealed class TopologyPage : UserControl, IPage
{
    private readonly AppServices _services;
    private readonly INavigator _navigator;
    private readonly TreePanel _tree = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 24) };
    private readonly List<(TextBlock Text, TopoValue Value, Button Node, string Summary)> _values = [];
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
        Rebuild();
        Update(_services.Hub.Latest);
    }

    public void OnHidden() => _visible = false;

    public void OnSample(SampleBatch batch)
    {
        Rebuild();
        Update(batch);
    }

    public void OnCatalogChanged() => MarkDirty();

    private void MarkDirty()
    {
        _dirty = true;
        if (_visible)
        {
            Rebuild();
            Update(_services.Hub.Latest);
        }
    }

    /// <summary>箱を作り直す(センサーの一覧・仕様が変わったときだけ)。</summary>
    private void Rebuild()
    {
        if (!_dirty)
        {
            return;
        }
        _dirty = false;
        _values.Clear();
        _tree.Children.Clear();

        var model = TopologyModel.Build(_services.Static, _services.Catalog);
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
        button.Click += (_, _) => _navigator.Go(PageInfo.ForDevice(node.Device));

        var panel = new StackPanel();
        panel.Children.Add(Text(node.Title, "Style.Text.Caption"));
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
        foreach (var value in node.Values)
        {
            var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = Text(value.Label, "Style.Text.Caption");
            label.VerticalAlignment = VerticalAlignment.Bottom;
            row.Children.Add(label);
            var text = Text(ValueFormat.NoValue, "Style.Text.Number");
            text.SetResourceReference(TextBlock.FontSizeProperty, large ? "Type.Title" : "Type.Heading");
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            panel.Children.Add(row);
            _values.Add((text, value, button, summary));
        }
        button.Content = panel;
        TreePanel.SetColumn(button, column);
        TreePanel.SetIsLeaf(button, leaf);
        _tree.Children.Add(button);
    }

    /// <summary>値の文字と色だけを更新する。色は、有効なアラートのルールの基準(解除値以上はアンバー、しきい値以上は赤)。</summary>
    private void Update(SampleBatch? batch)
    {
        var catalog = _services.Catalog;
        var spoken = new Dictionary<Button, string>();
        foreach (var (text, value, node, summary) in _values)
        {
            var key = catalog.Resolve(value.Ref);
            var number = key is { } k ? batch?.Values.GetValueOrDefault(k) : null;
            var shown = ValueFormat.FormatWithUnit(value.Kind, number);
            if (text.Text != shown)
            {
                text.Text = shown;
            }
            var level = key is { } alertKey ? _services.Alerts.LevelFor(alertKey, number) : AlertLevel.None;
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
            spoken[node] = (spoken.TryGetValue(node, out var soFar) ? soFar : summary) + $"、{value.Label} {shown}";
        }
        foreach (var (node, name) in spoken)
        {
            AutomationProperties.SetName(node, name);
        }
    }

    private static TextBlock Text(string text, string style)
    {
        var block = new TextBlock { Text = text };
        block.SetResourceReference(StyleProperty, style);
        return block;
    }
}
