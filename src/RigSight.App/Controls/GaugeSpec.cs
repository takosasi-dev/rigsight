// 値の表示部品に渡す目盛りの形と色の帯(画面設計書 5.1〜5.3、仕様書 FR-60・FR-61・§9.15)。
// ページが Core の GaugeScale とアラートのルールから作って渡す。部品は Core を見ない。
namespace RigSight.App.Controls;

/// <summary>色の帯(FR-61)。From &lt; To。Danger が false ならアンバー。</summary>
public sealed record GaugeBand(double From, double To, bool Danger);

/// <summary>目盛りの形。ページが Core の GaugeScale から作って渡す(部品は Core を見ない)。</summary>
public sealed record GaugeSpec(double Min, double Max, double MajorStep, double MinorStep, double TapePxPerUnit, IReadOnlyList<GaugeBand> Bands);
