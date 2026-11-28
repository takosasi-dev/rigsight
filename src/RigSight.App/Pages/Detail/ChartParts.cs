// 詳細と履歴のグラフで共通の、系列の見た目(色・線の形・軸)と、グラフの下の凡例。
// 最初の温度は温度の線(実線・Temp・強調)、最初の % の値は使用率の線(破線 5 4・Load)、ほかは足した順に Series3〜8(画面設計書 3.5・5.4)。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using RigSight.App.Controls;
using RigSight.Core.Format;
using RigSight.Core.Model;

namespace RigSight.App.Pages.Detail;

/// <summary>グラフに足す1本の材料。Times と Values は同じ長さ(NaN は切れ目)。</summary>
internal sealed record SeriesInput(string Name, SensorKind Kind, DateTime[] Times, double[] Values);

internal static class SeriesStyle
{
    public static string BrushKey(int index) => index switch
    {
        0 => "Brush.Temp",
        1 => "Brush.Load",
        _ => "Brush.Series" + Math.Min(index + 1, 8).ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public static string ThicknessKey(int index) => index switch
    {
        0 => "Line.Temp",
        1 => "Line.Load",
        _ => "Line.Series",
    };

    /// <summary>破線の長さ(px)。3本目以降は2本ごとに形を替える。</summary>
    public static double[]? Dash(int index) => index switch
    {
        0 => null,
        1 => [5, 4],
        2 or 3 => null,
        4 or 5 => [2, 3],
        _ => [8, 3, 2, 3],
    };

    /// <summary>軸を固定する種類(%: 使用率・制御・レベル)は 0〜100。</summary>
    public static (double Min, double Max)? FixedRange(SensorKind kind) =>
        ValueFormat.Unit(kind) == "%" ? (0, 100) : null;

    /// <summary>Throughput は値ごとに単位が変わるので、軸と吹き出しでは数字に単位を付けて出す。</summary>
    private static string UnitFor(SensorKind kind) => kind == SensorKind.Throughput ? "" : ValueFormat.Unit(kind);

    /// <summary>
    /// 系列ごとの見た目の番号(0 = 温度の線、1 = 使用率の線、2〜7 = Series3〜8)。色だけで区別しないよう(D-G2)、
    /// 温度と使用率は足した順ではなく種類で決める。番号が足りなくなったら空いている番号を使う。
    /// </summary>
    public static int[] Slots(IReadOnlyList<SensorKind> kinds)
    {
        var slots = new int[kinds.Count];
        var used = new bool[8];
        for (var i = 0; i < kinds.Count; i++)
        {
            var wanted = kinds[i] == SensorKind.Temperature ? 0 : ValueFormat.Unit(kinds[i]) == "%" ? 1 : -1;
            if (wanted >= 0 && !used[wanted])
            {
                slots[i] = wanted;
                used[wanted] = true;
            }
            else
            {
                slots[i] = -1;
            }
        }
        for (var i = 0; i < kinds.Count; i++)
        {
            if (slots[i] < 0)
            {
                var free = Array.FindIndex(used, 2, u => !u);
                free = free >= 0 ? free : Array.IndexOf(used, false);
                slots[i] = Math.Max(0, free);
                used[slots[i]] = true;
            }
        }
        return slots;
    }

    /// <summary>1本目の単位を左の軸、それと違う単位を右の軸にする。</summary>
    public static IReadOnlyList<ChartSeries> Build(IReadOnlyList<SeriesInput> inputs)
    {
        var result = new List<ChartSeries>(inputs.Count);
        var leftUnit = inputs.Count > 0 ? ValueFormat.Unit(inputs[0].Kind) : "";
        var slots = Slots([.. inputs.Select(x => x.Kind)]);
        for (var n = 0; n < inputs.Count; n++)
        {
            var s = inputs[n];
            var i = slots[n];
            var kind = s.Kind;
            result.Add(new ChartSeries
            {
                Name = s.Name,
                Unit = UnitFor(kind),
                Times = s.Times,
                Values = s.Values,
                BrushKey = BrushKey(i),
                ThicknessKey = ThicknessKey(i),
                Dash = Dash(i),
                Axis = ValueFormat.Unit(kind) == leftUnit ? 0 : 1,
                Range = FixedRange(kind),
                Emphasis = i == 0,
                Format = kind == SensorKind.Throughput ? v => ValueFormat.FormatWithUnit(kind, v) : v => ValueFormat.Format(kind, v),
            });
        }
        return result;
    }

    /// <summary>凡例と一覧に出す名前(「CPU Package [°C]」。単位の無い種類は名前だけ)。</summary>
    public static string LabelWithUnit(string name, SensorKind kind)
    {
        var unit = ValueFormat.Unit(kind);
        return unit.Length == 0 ? name : $"{name} [{unit}]";
    }

    /// <summary>グラフの下の凡例(線の見本 18 × 6 と名前)を作り直す。</summary>
    /// <param name="remove">渡すと、項目ごとに「×」(その系列をグラフから外す。引数は inputs の番号)を付ける。</param>
    public static void FillLegend(Panel panel, IReadOnlyList<SeriesInput> inputs, Action<int>? remove = null)
    {
        panel.Children.Clear();
        var slots = Slots([.. inputs.Select(x => x.Kind)]);
        for (var n = 0; n < inputs.Count; n++)
        {
            var i = slots[n];
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, remove is null ? 16 : 12, 0) };
            var line = new Line { X1 = 0, Y1 = 3, X2 = 18, Y2 = 3, StrokeThickness = 2, Width = 18, Height = 6, VerticalAlignment = VerticalAlignment.Center };
            line.SetResourceReference(Shape.StrokeProperty, BrushKey(i));
            if (Dash(i) is { } dash)
            {
                line.StrokeDashArray = new DoubleCollection(dash.Select(d => d / 2));
            }
            var label = LabelWithUnit(inputs[n].Name, inputs[n].Kind);
            var text = new TextBlock { Text = label, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(FrameworkElement.StyleProperty, "Style.Text.Caption");
            item.Children.Add(line);
            item.Children.Add(text);
            if (remove is not null)
            {
                item.Children.Add(RemoveButton(label, n, remove));
            }
            panel.Children.Add(item);
        }
    }

    /// <summary>凡例の「×」。押すとその系列をグラフから外す。</summary>
    private static Button RemoveButton(string label, int index, Action<int> remove)
    {
        var icon = new Path { Width = 10, Height = 10, Stretch = Stretch.Uniform, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        icon.SetResourceReference(Path.DataProperty, "Icon.Close");
        icon.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Control.Foreground))
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1),
        });
        var button = new Button { Content = icon, Width = 20, Height = 20, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "グラフから外す" };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Style.Button.Icon");
        System.Windows.Automation.AutomationProperties.SetName(button, $"{label} をグラフから外す");
        button.Click += (_, _) => remove(index);
        return button;
    }
}
