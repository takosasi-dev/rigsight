// センサーの別名の検査(仕様書 FR-14・E-24)。1〜32 文字で制御文字を含まない物だけが使える。
// 空・空白だけは「別名なし」(LHM の名前に戻る)。
namespace RigSight.Core.Catalog;

public static class Aliases
{
    public const int MaxLength = 32;

    public static bool IsValid(string? alias) =>
        !string.IsNullOrWhiteSpace(alias) && alias.Length <= MaxLength && !alias.Any(char.IsControl);

    /// <summary>別名が使えれば別名、使えなければ LHM の名前。</summary>
    public static string DisplayName(string? alias, string lhmName) => IsValid(alias) ? alias! : lhmName;
}
