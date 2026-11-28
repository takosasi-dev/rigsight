// 履歴のページの「前の範囲に戻る」: ドラッグで拡大する前の範囲を新しい順に覚える(古い物から捨てる)。
// 拡大する範囲が短すぎるときは、真ん中を保って最短の長さに広げる。
namespace RigSight.App.Pages.History;

public enum RangeChoice { Hour1, Hour6, Hour24, Day7, Custom }

/// <summary>範囲の選び方。Custom 以外は戻したときに今から数え直すので、From と To は読んだときの記録だけ。</summary>
public sealed record RangeState(RangeChoice Choice, DateTime FromUtc, DateTime ToUtc);

public sealed class RangeHistory
{
    /// <summary>覚える段の数。</summary>
    public const int Capacity = 8;

    /// <summary>拡大する範囲の最短の長さ。</summary>
    public static readonly TimeSpan MinSpan = TimeSpan.FromSeconds(30);

    private readonly List<RangeState> _items = [];

    public int Count => _items.Count;

    public void Push(RangeState state)
    {
        _items.Add(state);
        if (_items.Count > Capacity)
        {
            _items.RemoveAt(0);
        }
    }

    /// <summary>いちばん新しい物を取り出す。空なら null。</summary>
    public RangeState? Pop()
    {
        if (_items.Count == 0)
        {
            return null;
        }
        var last = _items[^1];
        _items.RemoveAt(_items.Count - 1);
        return last;
    }

    public void Clear() => _items.Clear();

    /// <summary>短すぎる範囲を、真ん中を保って min の長さに広げる。</summary>
    public static (DateTime FromUtc, DateTime ToUtc) Widen(DateTime fromUtc, DateTime toUtc, TimeSpan min)
    {
        if (toUtc - fromUtc >= min)
        {
            return (fromUtc, toUtc);
        }
        var middle = fromUtc + (toUtc - fromUtc) / 2;
        return (middle - min / 2, middle - min / 2 + min);
    }
}
