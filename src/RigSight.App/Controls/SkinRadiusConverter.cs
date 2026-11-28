// スタイルの中で、スキンの角丸(Radius.ControlValue などの double)から派生の角丸を作る変換。
// 使い方: Tag に DynamicResource で角丸を入れ、CornerRadius を Tag への Binding とこの変換で作る。
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RigSight.App.Controls;

/// <summary>
/// 引数 "pill" は角丸 4 以上のスキンで丸い端(それより小さいスキンではその角丸のまま)。数値の引数はその分だけ広げる・縮める(角丸 0 のスキンでは 0 のまま)。
/// </summary>
public sealed class SkinRadiusConverter : IValueConverter
{
    public static SkinRadiusConverter Instance { get; } = new();

    public static double Derive(double radius, string? parameter)
    {
        if (radius <= 0)
        {
            return 0;
        }
        if (string.Equals(parameter, "pill", StringComparison.Ordinal))
        {
            // 要素の高さの半分より大きい角丸は、Border が丸い端に詰める。角の立ったスキン(ゲーミング・グラスコックピット)は角のまま
            return radius >= 4 ? 999 : radius;
        }
        var offset = double.TryParse(parameter, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        return Math.Max(1, radius + offset);
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var radius = value is double d ? d : 0;
        return new CornerRadius(Derive(radius, parameter as string));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
