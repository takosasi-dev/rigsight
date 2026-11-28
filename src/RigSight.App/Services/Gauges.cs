// 値の表示部品(円弧ゲージ・丸型計器・テープ)に渡す目盛りの形を作る。
// 範囲と目盛りは Core の GaugeScale、色の帯は有効なアラートのルールから作る(D-22・FR-60・FR-61)。
using RigSight.App.Controls;
using RigSight.App.Themes;
using RigSight.Core.Layout;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.App.Services;

public static class Gauges
{
    /// <summary>
    /// そのセンサーの目盛りの形。既定の範囲が無い種類(電圧など)は null(どのスキンでも大きい数字で出す)。
    /// </summary>
    /// <param name="key">色の帯を引くセンサーの鍵。null なら帯なし。</param>
    /// <param name="custom">カードの設定で変えた範囲(無ければ既定)。</param>
    public static Controls.GaugeSpec? For(AppServices services, SensorKey? key, SensorKind kind, GaugeRange? custom = null)
    {
        if (GaugeScale.For(kind, custom) is not { } scale)
        {
            return null;
        }
        // 丸型計器とテープでは目盛りの間隔が違う(仕様書 9.15)
        var tape = SkinManager.Current.Display == ValueDisplayKind.Tape;
        var bands = new List<GaugeBand>();
        if (key is { } k && services.Alerts.Bands.TryGetValue(k, out var rules))
        {
            foreach (var rule in rules)
            {
                if (rule.Comparison == Comparison.GreaterOrEqual)
                {
                    Add(bands, rule.Clear, rule.Threshold, danger: false, scale);
                    Add(bands, rule.Threshold, scale.Max, danger: true, scale);
                }
                else
                {
                    Add(bands, scale.Min, rule.Threshold, danger: true, scale);
                    Add(bands, rule.Threshold, rule.Clear, danger: false, scale);
                }
            }
        }
        return new Controls.GaugeSpec(scale.Min, scale.Max,
            tape ? scale.TapeMajor : scale.DialMajor,
            tape ? scale.TapeMinor : scale.DialMinor,
            scale.TapePxPerUnit, bands);
    }

    private static void Add(List<GaugeBand> bands, double from, double to, bool danger, Core.Layout.GaugeSpec scale)
    {
        from = Math.Clamp(from, scale.Min, scale.Max);
        to = Math.Clamp(to, scale.Min, scale.Max);
        if (to > from)
        {
            bands.Add(new GaugeBand(from, to, danger));
        }
    }
}
