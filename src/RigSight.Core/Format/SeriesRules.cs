// グラフに系列を足せるかの判定(仕様書 FR-12・FR-54)。本数の上限と、単位の文字の種類が 2 つまで。
// 単位は 9.3 の単位の文字で数える(使用率・制御・レベルは同じ %、Data と SmallData は別)。
using RigSight.Core.Model;

namespace RigSight.Core.Format;

public enum SeriesAddResult { Ok, TooManySeries, TooManyUnits }

public static class SeriesRules
{
    public const int MaxSeries = 8;
    public const int MaxUnits = 2;
    public const string TooManySeriesMessage = "1つのグラフに出せるのは 8 本までです";
    public const string TooManyUnitsMessage = "単位が3種類になるため追加できません";

    /// <param name="current">今のグラフの系列の種類。</param>
    /// <param name="maxSeries">本数の上限(詳細のグラフは 8、カードは 4)。</param>
    public static SeriesAddResult CanAdd(IReadOnlyCollection<SensorKind> current, SensorKind adding, int maxSeries = MaxSeries)
    {
        if (current.Count >= maxSeries)
        {
            return SeriesAddResult.TooManySeries;
        }
        var units = current.Select(ValueFormat.Unit).Append(ValueFormat.Unit(adding)).Distinct(StringComparer.Ordinal).Count();
        return units > MaxUnits ? SeriesAddResult.TooManyUnits : SeriesAddResult.Ok;
    }

    /// <summary>断ったときの文(画面設計書 10 節)。Ok は null。</summary>
    public static string? Message(SeriesAddResult result) => result switch
    {
        SeriesAddResult.TooManySeries => TooManySeriesMessage,
        SeriesAddResult.TooManyUnits => TooManyUnitsMessage,
        _ => null,
    };
}
