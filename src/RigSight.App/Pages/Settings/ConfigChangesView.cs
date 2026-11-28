// 設定の「構成の変化」: 記録した変化(FR-70)を新しい順に、日時・項目・前 → 後 で出す。空なら「記録された変化はありません」。
// 一覧は仮想化を保つため ScrollViewer で包まず、分類の中身の高さいっぱいに置く。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RigSight.App.Pages.Settings;

public sealed record ConfigChangeRow(string At, string Item, string Change);

internal sealed class ConfigChangesView : Grid
{
    public ConfigChangesView(SettingsContext c)
    {
        var rows = c.Services.ConfigChanges.History
            .OrderByDescending(x => x.AtUtc)
            .Select(x => new ConfigChangeRow(Ui.LocalDateTime(x.AtUtc), x.Item, $"{x.Before} → {x.After}"))
            .ToList();
        if (rows.Count == 0)
        {
            var empty = Ui.Text("記録された変化はありません");
            empty.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Sub");
            Children.Add(Ui.Id(empty, "Settings.ConfigChanges.Empty"));
            return;
        }

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new ListBoxItem { IsHitTestVisible = false, Focusable = false, Content = Line(null), Margin = new Thickness(1, 0, 1, 0) };
        header.SetResourceReference(StyleProperty, "Style.ListRow");
        header.SetResourceReference(Control.BackgroundProperty, "Brush.Transparent");
        Children.Add(header);

        var list = new ListBox
        {
            ItemsSource = rows,
            ItemTemplate = new DataTemplate { VisualTree = LineFactory() },
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        list.SetResourceReference(StyleProperty, "Style.List");
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "Style.ListRow");
        list.SetResourceReference(Control.BackgroundProperty, "Brush.Surface");
        list.SetResourceReference(Control.ForegroundProperty, "Brush.Text");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(list, true);
        System.Windows.Automation.AutomationProperties.SetName(list, "構成の変化");
        SetRow(list, 1);
        Children.Add(Ui.Id(list, "Settings.ConfigChanges.List"));
    }

    /// <summary>見出しの行(日時・項目・前 → 後)。</summary>
    private static Grid Line(object? _)
    {
        var g = Columns();
        string[] titles = ["日時", "項目", "前 → 後"];
        for (var i = 0; i < titles.Length; i++)
        {
            var t = Ui.Caption(titles[i]);
            SetColumn(t, i);
            g.Children.Add(t);
        }
        return g;
    }

    private static Grid Columns()
    {
        var g = new Grid();
        // 行の文字は幅 + 右の余白 8 なので、見出しの列もその分だけ広げる
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(208) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        return g;
    }

    private static FrameworkElementFactory LineFactory()
    {
        // 行の部品の型紙(Grid の列は型紙で作れないので、幅を決めた文字を DockPanel に並べる)
        var dock = new FrameworkElementFactory(typeof(DockPanel));
        dock.SetValue(MarginProperty, new Thickness(0, 6, 0, 6));
        (string Path, double Width)[] cells = [(nameof(ConfigChangeRow.At), 140), (nameof(ConfigChangeRow.Item), 200), (nameof(ConfigChangeRow.Change), double.NaN)];
        foreach (var (path, width) in cells)
        {
            var t = new FrameworkElementFactory(typeof(TextBlock));
            t.SetBinding(TextBlock.TextProperty, new Binding(path));
            t.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            t.SetValue(WidthProperty, width);
            t.SetValue(MarginProperty, new Thickness(0, 0, 8, 0));
            t.SetResourceReference(TextBlock.FontSizeProperty, "Type.Table");
            dock.AppendChild(t);
        }
        return dock;
    }
}
