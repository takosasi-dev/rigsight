// 棒(ProgressBar・Slider など RangeBase)の値を 200 ms・ease-out で動かす添付プロパティ(画面設計書 9.1)。
// 使い方: Value の代わりに c:BarMotion.Value を結ぶ。アニメーション効果がオフ・読み込み前なら、動かさずにすぐ替える。
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace RigSight.App.Controls;

public static class BarMotion
{
    private static readonly Duration Length = new(TimeSpan.FromMilliseconds(200));
    private static readonly IEasingFunction Ease = MakeEase();

    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(double), typeof(BarMotion), new PropertyMetadata(0.0, OnValueChanged));

    public static double GetValue(DependencyObject d) => (double)d.GetValue(ValueProperty);
    public static void SetValue(DependencyObject d, double value) => d.SetValue(ValueProperty, value);

    private static CubicEase MakeEase()
    {
        var e = new CubicEase { EasingMode = EasingMode.EaseOut };
        e.Freeze();
        return e;
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RangeBase bar)
        {
            return;
        }
        var to = Math.Clamp((double)e.NewValue, bar.Minimum, Math.Max(bar.Minimum, bar.Maximum));
        if (bar.IsLoaded && SystemParameters.ClientAreaAnimation)
        {
            var animation = new DoubleAnimation(to, Length) { EasingFunction = Ease };
            animation.Freeze();
            bar.BeginAnimation(RangeBase.ValueProperty, animation);
        }
        else
        {
            bar.BeginAnimation(RangeBase.ValueProperty, null);
            bar.Value = to;
        }
    }
}
