// 値を1つ出す部品。今のスキンの Skin.Display と Gauge の有無で、大きい数字・円弧ゲージ・丸型計器・テープのどれかを子に1つ持つ(仕様書 D-20・FR-60)。
// 子は最初の大きさの計算のときに選び、スキンや Gauge が変わったら選び直す。プロパティは子へ結びつけて写す。
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using RigSight.App.Themes;

namespace RigSight.App.Controls;

public class ValueDisplay : ValuePart
{
    private ValuePart? _child;
    private ValueDisplayKind? _kind;

    /// <summary>出す部品の種類。範囲の無い値(Gauge が null か最小 &gt;= 最大)は、どのスキンでも大きい数字(FR-60)。</summary>
    internal static ValueDisplayKind KindFor(ValueDisplayKind skinDisplay, GaugeSpec? gauge) =>
        gauge is null || !(gauge.Max > gauge.Min) ? ValueDisplayKind.BigNumber : skinDisplay;

    /// <summary>今の子の種類(作る前は null)。</summary>
    internal ValueDisplayKind? CurrentKind => _kind;

    protected override int VisualChildrenCount => _child is null ? 0 : 1;

    protected override Visual GetVisualChild(int index) =>
        index == 0 && _child is not null ? _child : throw new ArgumentOutOfRangeException(nameof(index));

    protected override Size MeasureOverride(Size availableSize)
    {
        EnsureChild();
        _child!.Measure(availableSize);
        return _child.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _child?.Arrange(new Rect(finalSize));
        return finalSize;
    }

    protected override void OnPartPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPartPropertyChanged(e);
        if (e.Property == GaugeProperty)
        {
            InvalidateMeasure();
        }
    }

    protected override void OnSkinChanged() => InvalidateMeasure();

    /// <summary>子を今のスキンに合う種類にする(大きさの計算の前に呼ぶ。テストからも呼べる)。</summary>
    internal void EnsureChild()
    {
        var skin = TryFindResource("Skin.Display") is ValueDisplayKind k ? k : ValueDisplayKind.BigNumber;
        var kind = KindFor(skin, Gauge);
        if (_child is not null && _kind == kind)
        {
            return;
        }
        if (_child is not null)
        {
            RemoveVisualChild(_child);
        }
        _child = kind switch
        {
            ValueDisplayKind.ArcGauge => new ArcGauge(),
            ValueDisplayKind.RoundDial => new RoundDial(),
            ValueDisplayKind.Tape => new Tape(),
            _ => new BigNumber(),
        };
        foreach (var property in Shared)
        {
            _child.SetBinding(property, new Binding { Source = this, Path = new PropertyPath(property), Mode = BindingMode.OneWay });
        }
        AddVisualChild(_child);
        _kind = kind;
    }
}
