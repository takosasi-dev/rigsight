// 押したキーの組み合わせを設定の文字列(「Ctrl+Alt+O」の形)にする。使えるキーは A〜Z・0〜9・F1〜F24 だけ。
// 修飾キーの並びは Ctrl → Alt → Shift → Win。Ctrl・Alt・Win のどれも無い組み合わせは選べない(9.9: 修飾キーなしは不可。Shift だけは文字の入力を奪うので不可)。
using System.Windows.Input;

namespace RigSight.App.Pages.Settings;

internal static class HotkeyText
{
    /// <summary>組み合わせの文字列。使えない組み合わせなら null。</summary>
    public static string? Format(ModifierKeys modifiers, Key key)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0 || KeyName(key) is not { } name)
        {
            return null;
        }
        var parts = new List<string>(5);
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            parts.Add("Ctrl");
        }
        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            parts.Add("Alt");
        }
        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            parts.Add("Shift");
        }
        if (modifiers.HasFlag(ModifierKeys.Windows))
        {
            parts.Add("Win");
        }
        parts.Add(name);
        return string.Join('+', parts);
    }

    /// <summary>キーの名前(A〜Z・0〜9・F1〜F24)。それ以外は null。</summary>
    public static string? KeyName(Key key) => key switch
    {
        >= Key.A and <= Key.Z => key.ToString(),
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
        >= Key.F1 and <= Key.F24 => key.ToString(),
        _ => null,
    };
}
