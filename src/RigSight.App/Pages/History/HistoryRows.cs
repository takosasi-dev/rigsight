// 履歴のページの一覧の行: 値の選択(区分の見出しと列)、散布図の軸の候補、目印の一覧。
using System.Globalization;
using RigSight.App.Mvvm;
using RigSight.Core.Format;
using RigSight.Core.Model;

namespace RigSight.App.Pages.History;

public sealed record ColumnGroup(string Text);

public sealed class ColumnItem(SensorKey key, SensorKind kind, string name) : ObservableObject
{
    private bool _isChecked;

    public SensorKey Key { get; } = key;
    public SensorKind Kind { get; } = kind;
    public string Name { get; } = name;
    public string Unit { get; } = ValueFormat.Unit(kind);
    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }
}

/// <summary>散布図の軸の候補。Logged が false の物はログに無い(選ぶと案内が出る)。</summary>
public sealed record ScatterChoice(SensorKey Key, SensorKind Kind, string Name, bool Logged)
{
    public string Label => Detail.SeriesStyle.LabelWithUnit(Name, Kind);
}

public sealed class MarkerRow(Guid id, DateTime atUtc, string label) : ObservableObject
{
    private string _label = label;

    public Guid Id { get; } = id;
    public DateTime AtUtc { get; } = atUtc;
    public string ZoomName => $"目印「{SavedLabel}」の前後 10 分を見る";
    public string SavedLabel { get; set; } = label;
    public string TimeText { get; } = atUtc.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);
    public string Label { get => _label; set => Set(ref _label, value); }
    public string RemoveName => $"目印「{SavedLabel}」を消す";
}
