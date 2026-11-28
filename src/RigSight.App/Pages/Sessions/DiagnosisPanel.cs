// 1つのセッションのボトルネック診断(画面設計書 7.6 の Diag.*)を、保存した計数から出し直して組み立てる(FR-85〜FR-88)。
// 当たった判定はカード(3 列の格子。割合 34 px と、基準の位置に白い線を引いた棒)、当たらなかった判定は表にする。
// 文は Core の Diagnosis が返す物だけを使う(INV-14)。色はスキンのトークンを引く。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using RigSight.App.Pages.Settings;
using RigSight.Core.Format;
using RigSight.Core.Sessions;

namespace RigSight.App.Pages.Sessions;

internal static class DiagnosisPanel
{
    public static FrameworkElement Build(SessionRecord record, Action showHistory, Action<FrameworkElement> saveImage)
    {
        var result = Diagnosis.Evaluate(record.DiagCounts);
        var panel = Ui.Id(new StackPanel(), "Diag.Panel");

        // 題・名前・時刻・取得の回数・判定に使った GPU と、操作
        var header = Ui.Id(new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 16) }, "Diag.Header");
        var history = new Button { Content = "履歴のグラフで見る", Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        Ui.Styled(Ui.Id(history, "Diag.History"), "Style.Button.Small");
        history.Click += (_, _) => showHistory();
        var save = new Button { Content = "画像で保存", VerticalAlignment = VerticalAlignment.Top };
        Ui.Styled(Ui.Id(save, "Diag.Export"), "Style.Button.Small");
        save.Click += (_, _) => saveImage(panel);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(history);
        buttons.Children.Add(save);
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);

        var titles = new StackPanel();
        var title = Ui.Heading("ボトルネック診断");
        title.FontWeight = FontWeights.SemiBold;
        titles.Children.Add(title);
        var span = record.EndedAtUtc - record.StartedAtUtc;
        var end = record.EndedAtUtc.ToLocalTime().Date == record.StartedAtUtc.ToLocalTime().Date
            ? record.EndedAtUtc.ToLocalTime().ToString("HH:mm", Ui.Inv)
            : Ui.LocalDateTime(record.EndedAtUtc);
        titles.Children.Add(Spaced(Ui.Caption(
            $"「{record.Name}」 {Ui.LocalDateTime(record.StartedAtUtc)}〜{end}({Ui.Duration(span)}) ・ 取得 {record.DiagCounts.Samples.ToString(Ui.Inv)} 回"), 4));
        titles.Children.Add(Spaced(Ui.Caption("判定に使った GPU: " + (record.Gpu?.Name ?? ValueFormat.NoValue)), 2));
        if (SessionText.Fps(record) is { } fps)
        {
            titles.Children.Add(Ui.Id(Spaced(Ui.Caption(fps), 2), "Diag.Fps"));
        }
        header.Children.Add(titles);
        panel.Children.Add(header);

        if (result.BatteryNote)
        {
            panel.Children.Add(Ui.Id(Band(Diagnosis.BatteryText, note: true), "Diag.Battery"));
        }

        if (result.TooShort)
        {
            panel.Children.Add(Ui.Id(Spaced(Ui.Text(Diagnosis.TooShortText), 0, 16), "Diag.Short"));
        }
        else
        {
            if (result.VramSkipped)
            {
                panel.Children.Add(Ui.Id(Band(Diagnosis.VramSkippedText, note: false), "Diag.Vram"));
            }
            var hits = result.Hits;
            if (hits.Count > 0)
            {
                var grid = Ui.Id(new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 16) }, "Diag.Hits");
                foreach (var f in hits)
                {
                    grid.Children.Add(HitCard(f));
                }
                panel.Children.Add(grid);
            }
            else
            {
                panel.Children.Add(Ui.Id(Spaced(Ui.Text(Diagnosis.NoFindingText), 0, 16), "Diag.None"));
            }
            var misses = result.Findings.Where(f => !f.Hit).ToList();
            if (misses.Count > 0)
            {
                panel.Children.Add(Ui.Id(MissTable(misses), "Diag.Misses"));
            }
        }

        panel.Children.Add(Ui.Id(Spaced(Ui.Caption(Diagnosis.DisclaimerText), 16), "Diag.Note"));
        return panel;
    }

    private static T Spaced<T>(T element, double top, double bottom = 0) where T : FrameworkElement
    {
        element.Margin = new Thickness(0, top, 0, bottom);
        return element;
    }

    /// <summary>画面の中の帯(注意 / 案内)。</summary>
    public static Border Band(string text, bool note)
    {
        var t = Ui.Text(text, "Style.Text.Body");
        t.SetResourceReference(TextBlock.FontSizeProperty, "Type.Table");
        var border = new Border { Child = t, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 0, 16) };
        border.SetResourceReference(FrameworkElement.StyleProperty, note ? "Style.Banner.Note" : "Style.Banner.Info");
        border.SetResourceReference(Border.BackgroundProperty, note ? "Brush.Note.Bg" : "Brush.Surface");
        border.SetResourceReference(Border.BorderBrushProperty, note ? "Brush.Note.Stroke" : "Brush.Stroke");
        border.SetResourceReference(Border.BorderThicknessProperty, "Border.Line");
        border.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        t.SetResourceReference(TextBlock.ForegroundProperty, note ? "Brush.Note.Text" : "Brush.Text");
        return border;
    }

    private static Border HitCard(DiagnosisFinding finding)
    {
        var body = new StackPanel();

        var badgeText = new TextBlock { Text = "当たった", VerticalAlignment = VerticalAlignment.Center };
        badgeText.SetResourceReference(TextBlock.FontSizeProperty, "Type.Caption");
        badgeText.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Badge.Text");
        var badge = new Border { Child = badgeText, Height = 22, CornerRadius = new CornerRadius(11), Padding = new Thickness(10, 0, 10, 0), HorizontalAlignment = HorizontalAlignment.Left };
        badge.SetResourceReference(FrameworkElement.StyleProperty, "Style.Badge");
        badge.SetResourceReference(Border.BackgroundProperty, "Brush.Badge.Bg");
        body.Children.Add(badge);

        var conclusion = Ui.Heading(finding.Conclusion);
        conclusion.FontWeight = FontWeights.Bold;
        conclusion.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(conclusion);

        var scale = Application.Current?.TryFindResource("Type.Scale") is double s ? s : 1.0;
        foreach (var c in finding.Conditions)
        {
            var number = new TextBlock { Margin = new Thickness(0, 8, 0, 0) };
            number.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Number");
            number.SetResourceReference(TextBlock.FontWeightProperty, "Font.NumberWeight");
            number.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
            Typography.SetNumeralAlignment(number, FontNumeralAlignment.Tabular);
            number.Inlines.Add(new Run(SessionText.Percent(c.Percent)) { FontSize = 34 * scale });
            if (c.Percent is not null)
            {
                var unit = new Run(" %");
                unit.SetResourceReference(TextElement.FontSizeProperty, "Type.Heading");
                unit.SetResourceReference(TextElement.ForegroundProperty, "Brush.Sub");
                number.Inlines.Add(unit);
            }
            body.Children.Add(number);
            body.Children.Add(RatioBar(c.Percent, c.RequiredPct));
            var basis = Ui.Caption(c.Basis);
            basis.Margin = new Thickness(0, 4, 0, 0);
            body.Children.Add(basis);
        }

        var suggestion = Ui.Text(finding.Suggestion);
        suggestion.Margin = new Thickness(0, 12, 0, 0);
        body.Children.Add(suggestion);

        var card = new Border { Child = body, Padding = new Thickness(18, 16, 18, 16), Margin = new Thickness(6) };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Style.Card");
        card.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.Stroke");
        card.SetResourceReference(Border.BorderThicknessProperty, "Border.Card");
        card.SetResourceReference(Border.CornerRadiusProperty, "Radius.Card");
        AutomationProperties.SetAutomationId(card, "Diag.Hit." + finding.Rule);
        AutomationProperties.SetName(card, finding.Conclusion);
        return card;
    }

    /// <summary>高さ 10 の棒。地は Track、値は Temp、基準の位置に白い 2 px の線。</summary>
    private static Grid RatioBar(double? percent, int requiredPct)
    {
        var p = Math.Clamp(percent ?? 0, 0, 100);
        var bar = new Grid { Height = 10, Margin = new Thickness(0, 6, 0, 0) };

        var track = new Border();
        track.SetResourceReference(Border.BackgroundProperty, "Brush.Track");
        bar.Children.Add(track);

        var fill = new Grid();
        fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(p, GridUnitType.Star) });
        fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - p, GridUnitType.Star) });
        var value = new Border();
        value.SetResourceReference(Border.BackgroundProperty, "Brush.Temp");
        fill.Children.Add(value);
        bar.Children.Add(fill);

        var mark = new Grid();
        mark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(requiredPct, GridUnitType.Star) });
        mark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
        mark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - requiredPct, GridUnitType.Star) });
        var line = new Rectangle();
        line.SetResourceReference(Shape.FillProperty, "Brush.Shine");
        Grid.SetColumn(line, 1);
        mark.Children.Add(line);
        bar.Children.Add(mark);
        return bar;
    }

    /// <summary>当たらなかった判定の表(判定・値・基準)。</summary>
    private static Grid MissTable(IReadOnlyList<DiagnosisFinding> misses)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Table.Header(grid, "判定", "値", "基準");
        foreach (var f in misses)
        {
            Table.AddRow(grid,
                Table.Cell(f.Conclusion),
                Table.Cell(string.Join(" / ", f.Conditions.Select(c => c.Percent is null ? ValueFormat.NoValue : SessionText.Percent(c.Percent) + "%")), numeric: true),
                Table.Cell(string.Join("、かつ ", f.Conditions.Select(c => c.Basis))));
        }
        return grid;
    }
}

/// <summary>行数の少ない表を Grid で組む(見出しの行と、下に線を引いた行)。</summary>
internal static class Table
{
    public static void Header(Grid grid, params string[] titles)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < titles.Length; i++)
        {
            var t = Ui.Caption(titles[i]);
            t.Margin = new Thickness(8, 0, 8, 6);
            Grid.SetColumn(t, i);
            grid.Children.Add(t);
        }
        AddLine(grid, 0);
    }

    public static TextBlock Cell(string text, bool numeric = false)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.FontSizeProperty, "Type.Table");
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        if (numeric)
        {
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        }
        return t;
    }

    public static void AddRow(Grid grid, params FrameworkElement[] cells)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 32 });
        for (var i = 0; i < cells.Length; i++)
        {
            cells[i].Margin = new Thickness(8, 6, 8, 6);
            Grid.SetRow(cells[i], row);
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
        AddLine(grid, row);
    }

    private static void AddLine(Grid grid, int row)
    {
        var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
        line.SetResourceReference(Border.BackgroundProperty, "Brush.Stroke");
        Grid.SetRow(line, row);
        Grid.SetColumnSpan(line, Math.Max(1, grid.ColumnDefinitions.Count));
        grid.Children.Add(line);
    }
}
