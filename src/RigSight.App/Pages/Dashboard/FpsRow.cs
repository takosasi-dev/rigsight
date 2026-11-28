// ダッシュボードの GPU のカードの値の列に足す「FPS」の行。値がある時だけ出し、対象のプロセスの名前と下位 1% を小さく添える。
// 既定のカードの値(card.Small)には入れない。値は役割 Fps.Current と Fps.Low1 を AppServices から読む。
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Services;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Model;

namespace RigSight.App.Pages.Dashboard;

internal static class FpsRow
{
    public const string Label = "FPS";

    /// <summary>添え書き「ExampleGame.exe ・ 下位 1% 48」。名前も下位 1% も無ければ空。</summary>
    public static string Note(string? target, double? low1)
    {
        var low = low1 is { } l && double.IsFinite(l) ? "下位 1% " + ValueFormat.Format(SensorKind.FrameRate, l) : null;
        return string.Join(" ・ ", new[] { target, low }.Where(x => !string.IsNullOrEmpty(x)));
    }

    public static FrameworkElement Build(AppServices s, List<Action<SampleBatch?>> updates)
    {
        var grid = new Grid { Visibility = Visibility.Collapsed }.At(bottom: 4).Id("Dash.CardGpu.Fps");
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var caption = Ui.Text(Label, "Style.Text.Caption");
        grid.Children.Add(caption);
        var value = Ui.Number("Type.Table").At(left: 8);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
        var note = Ui.Text("", "Style.Text.Small");
        note.TextWrapping = TextWrapping.NoWrap;
        note.TextTrimming = TextTrimming.CharacterEllipsis;
        note.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Sub");
        Grid.SetRow(note, 1);
        Grid.SetColumnSpan(note, 2);
        grid.Children.Add(note);
        updates.Add(b =>
        {
            var current = b is null ? null : s.Value(RoleIds.FpsCurrent, b);
            var has = current is { } c && double.IsFinite(c);
            grid.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            value.Text = has ? ValueFormat.FormatWithUnit(SensorKind.FrameRate, current) : "";
            note.Text = Note(s.FpsTargetName, b is null ? null : s.Value(RoleIds.FpsLow1, b));
            note.Visibility = note.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            System.Windows.Automation.AutomationProperties.SetName(grid, $"{Label} {value.Text} {note.Text}");
        });
        return grid;
    }
}
