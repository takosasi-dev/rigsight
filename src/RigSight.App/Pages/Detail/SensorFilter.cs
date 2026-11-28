// センサーの「名前で探す」。入れた文字を表示名か LHM の名前に含む行だけを残す(大文字小文字を区別しない)。
// 見出しの行は、その下に残る行があるときだけ残す。詳細の表と、ダッシュボードの編集のパネルで使う。
namespace RigSight.App.Pages.Detail;

internal static class SensorFilter
{
    /// <summary>探す文字が空(空白だけを含む)なら true。そうでなければ、名前のどれかが含んでいるか。</summary>
    public static bool Matches(string? query, params string?[] names)
    {
        var q = query?.Trim() ?? "";
        return q.Length == 0 || names.Any(n => n is not null && n.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>表の行(GroupRow と SensorRow の平らな並び)を絞る。探す文字が空なら元の並びのまま。</summary>
    public static List<object> Apply(IReadOnlyList<object> items, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [.. items];
        }
        var result = new List<object>(items.Count);
        // まだ下に行が出ていない見出し(ハードウェア → 種類の順)。行が残ったら、その時に出す
        var pending = new List<GroupRow>();
        foreach (var item in items)
        {
            switch (item)
            {
                case GroupRow group:
                    pending.RemoveAll(g => g.Level >= group.Level);
                    pending.Add(group);
                    break;
                case SensorRow row when Matches(query, row.Name, row.Info.LhmName):
                    result.AddRange(pending);
                    pending.Clear();
                    result.Add(row);
                    break;
            }
        }
        return result;
    }

    /// <summary>表の行のうちのセンサーの行の数。</summary>
    public static int CountRows(IEnumerable<object> items) => items.Count(i => i is SensorRow);

    /// <summary>件数の文字。絞っていなければ「n 件」、絞っていれば「m / n 件」。</summary>
    public static string CountText(int shown, int total, string? query) =>
        string.IsNullOrWhiteSpace(query) ? $"{total} 件" : $"{shown} / {total} 件";
}
