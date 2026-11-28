// 履歴のグラフの下の表: 値ごとの線の見本と名前、範囲の最小・最大・平均・最大の時刻。凡例を兼ね、行を押すとその線を隠す / 出す。
// 値の文字は線の色、隠している行は薄くして名前に取り消し線を引く(色だけで区別しない)。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using RigSight.App.Pages.Detail;
using RigSight.Core.Format;
using RigSight.Core.Log;
using RigSight.Core.Model;

namespace RigSight.App.Pages.History;

/// <param name="Slot">線の見た目の番号(SeriesStyle.Slots)。</param>
internal sealed record StatsRow(SensorKey Key, string Name, SensorKind Kind, int Slot, SeriesStats? Stats, bool Hidden);

internal static class StatsTable
{
    private const double HiddenOpacity = 0.45;

    /// <summary>最大の時刻の書式(ローカル時刻)。24 時間以下は時刻だけ、それより長いと日付も。</summary>
    public static string TimeFormat(TimeSpan span) => span <= TimeSpan.FromHours(24) ? "HH:mm:ss" : "M/d HH:mm:ss";

    /// <summary>値の文字(単位は名前の欄に出す。転送速度は値ごとに単位が変わるので付ける)。</summary>
    public static string ValueText(SensorKind kind, double? value) =>
        kind == SensorKind.Throughput ? ValueFormat.FormatWithUnit(kind, value) : ValueFormat.Format(kind, value);

    /// <summary>読み上げの名前(「CPU Package [°C] 最大 85.0 平均 70.2 グラフに表示中」)。</summary>
    public static string SpokenName(StatsRow row)
    {
        var label = SeriesStyle.LabelWithUnit(row.Name, row.Kind);
        var state = row.Hidden ? "グラフから隠しています" : "グラフに表示中";
        if (row.Stats is not { } s)
        {
            return $"{label} 値なし {state}";
        }
        return $"{label} 最小 {ValueText(row.Kind, s.Min)} 最大 {ValueText(row.Kind, s.Max)} 平均 {ValueText(row.Kind, s.Mean)} {state}";
    }

    public static void Fill(Panel panel, IReadOnlyList<StatsRow> rows, TimeSpan span, Action<SensorKey> toggle)
    {
        panel.Children.Clear();
        if (rows.Count == 0)
        {
            return;
        }
        Grid.SetIsSharedSizeScope(panel, true);

        var header = Row();
        header.Margin = new Thickness(4, 0, 4, 2); // 行のボタンの内側の余白に合わせる
        AddText(header, 0, "値(押すと線を隠す / 出す)", "Brush.Sub", false, TextAlignment.Left);
        AddText(header, 1, "最小", "Brush.Sub", false, TextAlignment.Right);
        AddText(header, 2, "最大", "Brush.Sub", false, TextAlignment.Right);
        AddText(header, 3, "平均", "Brush.Sub", false, TextAlignment.Right);
        AddText(header, 4, "最大の時刻", "Brush.Sub", false, TextAlignment.Right);
        panel.Children.Add(header);

        var format = TimeFormat(span);
        foreach (var row in rows)
        {
            var grid = Row();
            var brush = SeriesStyle.BrushKey(row.Slot);
            // DockPanel にして、長い名前を省略記号で切る(横の StackPanel では切れない)
            var name = new DockPanel { LastChildFill = true };
            var line = new Line { X1 = 0, Y1 = 3, X2 = 18, Y2 = 3, StrokeThickness = 2, Width = 18, Height = 6, VerticalAlignment = VerticalAlignment.Center };
            line.SetResourceReference(Shape.StrokeProperty, brush);
            if (SeriesStyle.Dash(row.Slot) is { } dash)
            {
                line.StrokeDashArray = new DoubleCollection(dash.Select(d => d / 2));
            }
            var text = new TextBlock
            {
                Text = SeriesStyle.LabelWithUnit(row.Name, row.Kind),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextDecorations = row.Hidden ? TextDecorations.Strikethrough : null,
            };
            text.SetResourceReference(TextBlock.FontSizeProperty, "Type.Caption");
            text.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
            name.Children.Add(line);
            name.Children.Add(text);
            grid.Children.Add(name);

            var s = row.Stats;
            AddText(grid, 1, ValueText(row.Kind, s?.Min), brush, true, TextAlignment.Right);
            AddText(grid, 2, ValueText(row.Kind, s?.Max), brush, true, TextAlignment.Right);
            AddText(grid, 3, ValueText(row.Kind, s?.Mean), brush, true, TextAlignment.Right);
            AddText(grid, 4, s is null ? ValueFormat.NoValue : s.MaxAtUtc.ToLocalTime().ToString(format, CultureInfo.InvariantCulture), "Brush.Sub", true, TextAlignment.Right);

            var button = new ToggleButton
            {
                Content = grid,
                IsChecked = !row.Hidden,
                Opacity = row.Hidden ? HiddenOpacity : 1,
                ToolTip = row.Hidden ? "押すと線を出します" : "押すと線を隠します",
            };
            button.SetResourceReference(FrameworkElement.StyleProperty, "History.StatsRow");
            AutomationProperties.SetName(button, SpokenName(row));
            AutomationProperties.SetAutomationId(button, "History.Stats." + row.Key.Identifier);
            var key = row.Key;
            button.Click += (_, _) => toggle(key);
            panel.Children.Add(button);
        }
    }

    private static Grid Row()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 96 });
        foreach (var group in new[] { "Min", "Max", "Mean", "At" })
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "HistoryStats" + group });
        }
        return grid;
    }

    private static void AddText(Grid grid, int column, string text, string brushKey, bool number, TextAlignment alignment)
    {
        var block = new TextBlock
        {
            Text = text,
            TextAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(column == 0 ? 0 : 16, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        block.SetResourceReference(TextBlock.FontSizeProperty, number ? "Type.Table" : "Type.Caption");
        if (number)
        {
            block.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Number");
            System.Windows.Documents.Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        }
        Grid.SetColumn(block, column);
        grid.Children.Add(block);
    }
}
