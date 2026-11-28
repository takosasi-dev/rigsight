// CSV のログと履歴の読み込みで共有する公開の型と、meta.json の形(仕様書 9.6)。
// 書き手と読み手はこの形だけで結ばれる。
using RigSight.Core.Model;

namespace RigSight.Core.Log;

public enum LogStateKind { Running, Paused, Disabled, Stopped }

/// <param name="Reason">Stopped のときの理由(「容量不足」など)。それ以外は null。</param>
/// <param name="CurrentFile">書いている CSV のパス。まだ始めていなければ null。</param>
public sealed record LogState(LogStateKind Kind, string? Reason, string? CurrentFile);

public sealed record LogColumn(SensorKey Key, string Header, SensorKind Kind, string Unit, DeviceKind? Device);

/// <summary>1つの値の履歴。Values の NaN は線の切れ目と値なしの両方。</summary>
public sealed record HistorySeries(LogColumn Column, DateTime[] TimesUtc, double[] Values);

public sealed record HistoryResult(IReadOnlyList<HistorySeries> Series, int SkippedRows, IReadOnlyList<string> UnreadableFiles, bool RangeTooLong);

public readonly record struct ScatterPoint(DateTime UtcAt, double X, double Y);

public enum ScatterStatus
{
    Ok,
    /// <summary>X か Y の鍵が、範囲のどのログにも無い(「この値はログに記録されていません」)。</summary>
    NotLogged,
    /// <summary>両方ともログにあるが、同じ行に揃った所が無い(E-48)。</summary>
    NoCommonRows,
}

public sealed record ScatterResult(
    IReadOnlyList<ScatterPoint> Points, ScatterStatus Status, int SkippedRows,
    IReadOnlyList<string> UnreadableFiles, bool RangeTooLong);

internal sealed record LogMetaColumn(string Header, string Key, SensorKind Kind, string Unit, DeviceKind? Device);

internal sealed record LogMeta(int SchemaVersion, DateTime StartedAtUtc, int LogIntervalSeconds, List<LogMetaColumn> Columns)
{
    public const int CurrentSchema = 1;
}
