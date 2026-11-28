// オーバーレイのプリセットの複製: 中身を全部写した別のプリセットと、その名前(「<元の名前> のコピー」を 20 文字に収める)。
// 写しは JSON を通して作る(行・値・書体などの入れ子を元と共有しないように)。
using System.Text.Json;
using RigSight.Core.Infra;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings.Overlay;

public static class PresetCopy
{
    public const string Suffix = " のコピー";

    /// <summary>
    /// 「<元の名前> のコピー」。長いときは元の名前を切って、後ろの「のコピー」を残す。同じ名前があれば数字を足す。
    /// コピーをさらに複製したときは「のコピー のコピー」と重ねず、「のコピー 2」のように数字を進める。
    /// </summary>
    public static string CopyName(string original, IReadOnlyCollection<string> taken)
    {
        var max = SettingsValidator.MaxPresetNameLength;
        var marker = original.LastIndexOf(Suffix, StringComparison.Ordinal);
        if (marker > 0 && original[(marker + Suffix.Length)..].Trim().All(char.IsAsciiDigit))
        {
            original = original[..marker];
        }
        for (var n = 1; ; n++)
        {
            var suffix = n == 1 ? Suffix : $"{Suffix} {n}";
            var head = original.Length + suffix.Length <= max ? original : original[..Math.Max(0, max - suffix.Length)].TrimEnd();
            var name = (head + suffix).Trim();
            if (!taken.Contains(name))
            {
                return name;
            }
        }
    }

    /// <summary>中身を全部写したプリセット(名前は CopyName)。</summary>
    public static OverlayPreset Duplicate(OverlayPreset source, IReadOnlyCollection<string> taken)
    {
        var copy = JsonSerializer.Deserialize<OverlayPreset>(JsonSerializer.Serialize(source, JsonFile.Options), JsonFile.Options)
            ?? throw new InvalidOperationException("プリセットを写せませんでした");
        copy.Name = CopyName(source.Name, taken);
        return copy;
    }
}
