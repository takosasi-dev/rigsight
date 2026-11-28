// 2つのセッションを比べる表(画面設計書 7.6 の Session.Compare・FR-66)と、2つの診断の結論を並べた欄(FR-89)。
// 「今回」は新しい方、「前回」は古い方で、差は 今回 − 前回。温度と使用率の差は、下がった方を Better、上がった方を Temp の色にする。
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Pages.Settings;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Sessions;

namespace RigSight.App.Pages.Sessions;

internal static class ComparePanel
{
    public static FrameworkElement Build(SessionRecord older, SessionRecord newer, Action<FrameworkElement> saveImage)
    {
        var cmp = SessionComparer.Compare(older, newer);
        var panel = Ui.Id(new StackPanel(), "Session.Compare");

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var save = new Button { Content = "画像で保存", VerticalAlignment = VerticalAlignment.Top };
        Ui.Styled(Ui.Id(save, "Session.Compare.Export"), "Style.Button.Small");
        save.Click += (_, _) => saveImage(panel);
        DockPanel.SetDock(save, Dock.Right);
        header.Children.Add(save);
        var titles = new StackPanel();
        titles.Children.Add(Ui.Heading("セッションの比較"));
        var a = Ui.Caption($"今回「{newer.Name}」 {Ui.LocalDateTime(newer.StartedAtUtc)}({Ui.Duration(newer.EndedAtUtc - newer.StartedAtUtc)})");
        a.Margin = new Thickness(0, 4, 0, 0);
        titles.Children.Add(a);
        titles.Children.Add(Ui.Caption($"前回「{older.Name}」 {Ui.LocalDateTime(older.StartedAtUtc)}({Ui.Duration(older.EndedAtUtc - older.StartedAtUtc)})"));
        header.Children.Add(titles);
        panel.Children.Add(header);

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 24) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 140 });
        for (var i = 0; i < 6; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 92 });
        }
        Table.Header(grid, "値", "今回 最大", "今回 平均", "前回 最大", "前回 平均", "差 最大", "差 平均");
        foreach (var v in cmp.Values)
        {
            var kind = Roles.Find(v.ValueRef)?.Kind ?? SensorKind.Other;
            Table.AddRow(grid,
                Table.Cell(Roles.Find(v.ValueRef)?.Label ?? v.ValueRef),
                Number(kind, v.MaxB), Number(kind, v.AvgB), Number(kind, v.MaxA), Number(kind, v.AvgA),
                Diff(kind, v.MaxDiff), Diff(kind, v.AvgDiff));
        }
        // 見出しを数字に合わせて右へ寄せる
        foreach (var t in grid.Children.OfType<TextBlock>().Where(t => Grid.GetRow(t) == 0 && Grid.GetColumn(t) > 0))
        {
            t.HorizontalAlignment = HorizontalAlignment.Right;
        }
        panel.Children.Add(Ui.Id(grid, "Session.Compare.Table"));

        var diag = new Grid();
        diag.ColumnDefinitions.Add(new ColumnDefinition());
        diag.ColumnDefinitions.Add(new ColumnDefinition());
        diag.Children.Add(DiagnosisColumn("今回の診断", cmp.DiagnosisB, 0));
        diag.Children.Add(DiagnosisColumn("前回の診断", cmp.DiagnosisA, 1));
        panel.Children.Add(Ui.Id(diag, "Session.Compare.Diagnosis"));

        var note = Ui.Caption(Diagnosis.DisclaimerText);
        note.Margin = new Thickness(0, 16, 0, 0);
        panel.Children.Add(Ui.Id(note, "Diag.Note"));
        return panel;
    }

    private static TextBlock Number(SensorKind kind, double? value)
    {
        var t = Table.Cell(ValueFormat.FormatWithUnit(kind, value), numeric: true);
        t.HorizontalAlignment = HorizontalAlignment.Right;
        t.TextWrapping = TextWrapping.NoWrap;
        return t;
    }

    private static TextBlock Diff(SensorKind kind, double? diff)
    {
        var t = Number(kind, diff);
        if (diff is not { } d)
        {
            return t;
        }
        var rounded = Math.Round(d, ValueFormat.Decimals(kind), MidpointRounding.AwayFromZero);
        if (rounded > 0)
        {
            t.Text = "+" + t.Text;
        }
        if (kind is SensorKind.Temperature or SensorKind.Load && rounded != 0)
        {
            t.SetResourceReference(TextBlock.ForegroundProperty, rounded < 0 ? "Brush.Better" : "Brush.Temp");
        }
        return t;
    }

    private static StackPanel DiagnosisColumn(string title, DiagnosisResult result, int column)
    {
        var col = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 12, 0, column == 0 ? 12 : 0, 0) };
        var head = Ui.Text(title);
        head.FontWeight = FontWeights.SemiBold;
        col.Children.Add(head);
        var lines = new List<string>();
        if (result.BatteryNote)
        {
            lines.Add(Diagnosis.BatteryText);
        }
        lines.Add(SessionText.Conclusion(result));
        if (!result.TooShort && result.VramSkipped)
        {
            lines.Add(Diagnosis.VramSkippedText);
        }
        foreach (var line in lines)
        {
            var t = Ui.Text(line);
            t.Margin = new Thickness(0, 6, 0, 0);
            col.Children.Add(t);
        }
        Grid.SetColumn(col, column);
        return col;
    }
}
