// FPS の対象にしないプロセスの名前の一覧の検査と、画面の入力(1 行に 1 つ)からの読み取り。
// 名前は exe の名前だけ(フォルダの区切り・制御文字は不可)。大文字小文字を区別せずに重複を除き、32 個まで。
using RigSight.Core.Settings;

namespace RigSight.Core.Fps;

public static class ExcludedNames
{
    public const int MaxLength = 64;

    public static bool IsValid(string? name) =>
        name is { Length: >= 1 and <= MaxLength } && name.Trim() == name
        && !name.Any(char.IsControl) && name.IndexOfAny(['\\', '/', ':']) < 0;

    /// <summary>前後の空白を除き、使えない名前・重複を捨て、上限で切る。捨てた数を返す。</summary>
    public static (List<string> Names, int Dropped) Clean(IEnumerable<string?> names)
    {
        var kept = new List<string>();
        var dropped = 0;
        foreach (var raw in names)
        {
            var name = raw?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }
            if (!IsValid(name) || kept.Contains(name, StringComparer.OrdinalIgnoreCase) || kept.Count >= FpsSettings.MaxExcluded)
            {
                dropped++;
                continue;
            }
            kept.Add(name);
        }
        return (kept, dropped);
    }

    /// <summary>画面の入力欄(改行かカンマで区切る)を読む。</summary>
    public static (List<string> Names, int Dropped) Parse(string text) => Clean(text.Split(['\r', '\n', ',']));
}
