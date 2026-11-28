// 詳細ページのセンサーの表の行(見出しの行とセンサーの行)。表は平らな一覧で、見出しも1行として入れる。
// 取得のたびに作り直さず、値の文字だけを差し替える(仕様書 FR-11・画面設計書 5.6)。
using System.Globalization;
using RigSight.App.Mvvm;
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Sampling;

namespace RigSight.App.Pages.Detail;

/// <param name="Level">0 はハードウェア、1 はセンサーの種類。</param>
public sealed record GroupRow(string Text, int Level);

public sealed class SensorRow(SensorInfo info, string name, bool hidden) : ObservableObject
{
    private string _name = name;
    private string _current = ValueFormat.NoValue;
    private string _min = ValueFormat.NoValue;
    private string _max = ValueFormat.NoValue;
    private string _avg = ValueFormat.NoValue;
    private int _seriesIndex = -1;
    private bool _isEditing;
    private string _editText = "";

    public SensorInfo Info { get; } = info;
    public SensorKey Key => Info.Key;
    public bool IsHidden { get; } = hidden;

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value))
            {
                Raise(nameof(ChartButtonName));
            }
        }
    }

    /// <summary>別名があるときの LHM の名前(吹き出し)。</summary>
    public string ToolTipText => Name == Info.LhmName ? Name : $"{Name}({Info.LhmName})";

    public string Current { get => _current; private set => Set(ref _current, value); }
    public string Min { get => _min; private set => Set(ref _min, value); }
    public string Max { get => _max; private set => Set(ref _max, value); }
    public string Avg { get => _avg; private set => Set(ref _avg, value); }
    private string _unit = ValueFormat.Unit(info.Kind);

    /// <summary>単位の欄。Throughput は4つの値で同じ単位(最大の値に合う KB/s・MB/s)にそろえる。</summary>
    public string Unit { get => _unit; private set => Set(ref _unit, value); }

    /// <summary>グラフの何本目か(入っていなければ -1)。値の文字の色に使う。</summary>
    public int SeriesIndex
    {
        get => _seriesIndex;
        set
        {
            if (Set(ref _seriesIndex, value))
            {
                Raise(nameof(InChart));
                Raise(nameof(ChartButtonText));
                Raise(nameof(ChartButtonName));
            }
        }
    }

    public bool InChart => _seriesIndex >= 0;
    public string ChartButtonText => InChart ? "グラフ中" : "グラフに足す";
    public string ChartButtonName => InChart ? $"{Name} をグラフから外す" : $"{Name} をグラフに足す";

    public bool IsEditing { get => _isEditing; set => Set(ref _isEditing, value); }
    public string EditText { get => _editText; set => Set(ref _editText, value); }

    /// <summary>今の値と、最小・最大・平均の文字を差し替える。</summary>
    public void Update(double? current, SensorStats? stats)
    {
        var kind = Info.Kind;
        if (kind != SensorKind.Throughput)
        {
            Current = ValueFormat.Format(kind, current);
            Min = ValueFormat.Format(kind, stats?.Min);
            Max = ValueFormat.Format(kind, stats?.Max);
            Avg = ValueFormat.Format(kind, stats?.Avg);
            return;
        }
        // 4つの値のうち最も大きい物で単位を決め、ほかも同じ単位で出す(欄の幅に収め、桁を見比べやすくする)
        var largest = new[] { current, stats?.Min, stats?.Max, stats?.Avg }.Where(v => v is { } d && double.IsFinite(d)).Select(v => Math.Abs(v!.Value)).DefaultIfEmpty(0).Max();
        var (_, unit) = ValueFormat.Split(kind, largest);
        var divisor = unit switch { "MB/s" => 1024.0 * 1024, "KB/s" => 1024.0, _ => 1.0 };
        string F(double? v) => v is { } d && double.IsFinite(d) ? (d / divisor).ToString("F1", CultureInfo.InvariantCulture) : ValueFormat.NoValue;
        Unit = unit;
        Current = F(current);
        Min = F(stats?.Min);
        Max = F(stats?.Max);
        Avg = F(stats?.Avg);
    }
}
