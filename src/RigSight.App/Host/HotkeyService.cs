// ホットキー(仕様書 9.9・FR-44・FR-45): メイン画面と別の隠しウィンドウで RegisterHotKey し、WM_HOTKEY だけを受ける。
// 設定が変わったら変わった組み合わせだけ登録し直す。失敗は通知と applog に出し、別の組み合わせへ振り替えない。
using System.Windows.Input;
using System.Windows.Interop;
using RigSight.App.Native;
using RigSight.App.Services;
using RigSight.App.Windows;
using RigSight.Core.Settings;

namespace RigSight.App.Host;

public sealed class HotkeyService : IDisposable
{
    private sealed record Binding(int Id, string Name, Func<HotkeySettings, string> Read, Action Run);

    private readonly AppServices _services;
    private readonly HwndSource _window;
    private readonly List<Binding> _bindings;
    /// <summary>設定の名前 → 最後に当てた組み合わせ。</summary>
    private readonly Dictionary<string, string> _applied = [];
    private readonly HashSet<int> _registered = [];
    private readonly HashSet<string> _failures = [];

    public HotkeyService(AppServices services, OverlayController overlay, MiniController mini)
    {
        _services = services;
        _bindings =
        [
            new(1, nameof(HotkeySettings.OverlayToggle), h => h.OverlayToggle, () =>
            {
                if (!overlay.Toggle())
                {
                    services.Notify("RigSight", "オーバーレイに出す行がありません");
                }
            }),
            new(2, nameof(HotkeySettings.MiniToggle), h => h.MiniToggle, mini.Toggle),
            new(3, nameof(HotkeySettings.SessionToggle), h => h.SessionToggle, services.ToggleSession),
            new(4, nameof(HotkeySettings.Marker), h => h.Marker, () => services.AddMarker()),
            new(5, nameof(HotkeySettings.OverlayNextPreset), h => h.OverlayNextPreset, overlay.NextPreset),
        ];
        // メッセージだけのウィンドウ(HWND_MESSAGE)。画面には出ない
        _window = new HwndSource(new HwndSourceParameters("RigSight.Hotkeys") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new nint(-3) });
        _window.AddHook(WndProc);
        Apply();
        services.SettingsChanged += Apply;
    }

    /// <summary>登録に失敗している設定の名前(HotkeySettings のプロパティ名。設定の画面が読む)。</summary>
    public IReadOnlyCollection<string> Failures => _failures;

    /// <summary>Failures が変わった。</summary>
    public event Action? FailuresChanged;

    private bool _suspended;

    /// <summary>設定の欄で組み合わせを押している間は、全部の登録を外す(押したキーが欄に届くように。動作も起こさない)。戻すと今の設定で登録し直す。</summary>
    public void SetSuspended(bool suspended)
    {
        if (_suspended == suspended)
        {
            return;
        }
        _suspended = suspended;
        if (suspended)
        {
            foreach (var id in _registered.ToList())
            {
                Unregister(id);
            }
            _applied.Clear();
        }
        else
        {
            Apply();
        }
    }

    private void Apply()
    {
        if (_suspended)
        {
            return;
        }
        var hotkeys = _services.Settings.Hotkeys;
        var changed = _bindings.Where(b => _applied.GetValueOrDefault(b.Name) != b.Read(hotkeys)).ToList();
        if (changed.Count == 0)
        {
            return;
        }
        // 入れ替え(A と B の組み合わせを交換)でもぶつからないように、先に全部外してから登録する
        foreach (var b in changed)
        {
            Unregister(b.Id);
        }
        foreach (var b in changed)
        {
            var combo = b.Read(hotkeys);
            _applied[b.Name] = combo;
            _failures.Remove(b.Name);
            if (string.IsNullOrWhiteSpace(combo))
            {
                _services.Log.Information("ホットキー {Name} は未設定です", b.Name);
                continue;
            }
            if (!HotkeyCombo.TryParse(combo, out var mods, out var vk))
            {
                _failures.Add(b.Name);
                _services.Log.Warning("ホットキー {Name} の組み合わせ {Combo} を読めません", b.Name, combo);
                continue;
            }
            if (Hotkeys.RegisterHotKey(_window.Handle, b.Id, mods | Hotkeys.ModNoRepeat, vk))
            {
                _registered.Add(b.Id);
                _services.Log.Information("ホットキー {Name} を {Combo} で登録しました", b.Name, combo);
            }
            else
            {
                var error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
                _failures.Add(b.Name);
                _services.Log.Warning("ホットキー {Name} を {Combo} で登録できませんでした(エラー {Error})", b.Name, combo, error);
                _services.Notify("RigSight", $"{combo} は他のアプリが使っています");
            }
        }
        FailuresChanged?.Invoke();
    }

    private void Unregister(int id)
    {
        if (_registered.Remove(id))
        {
            Hotkeys.UnregisterHotKey(_window.Handle, id);
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Hotkeys.WmHotkey && _bindings.FirstOrDefault(b => b.Id == (int)wParam) is { } binding)
        {
            handled = true;
            binding.Run();
        }
        return 0;
    }

    public void Dispose()
    {
        _services.SettingsChanged -= Apply;
        foreach (var id in _registered.ToList())
        {
            Unregister(id);
        }
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }
}

/// <summary>「Ctrl+Alt+O」の形の組み合わせの読み取り(窓が要らない純粋な関数)。</summary>
internal static class HotkeyCombo
{
    /// <summary>修飾キー(Ctrl / Alt / Shift / Win)を1つ以上と、キーを1つ。修飾キーなし・知らない名前は false。</summary>
    internal static bool TryParse(string combo, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        var parts = combo.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false;
        }
        foreach (var m in parts[..^1])
        {
            var bit = m.ToUpperInvariant() switch
            {
                "CTRL" => Hotkeys.ModControl,
                "ALT" => Hotkeys.ModAlt,
                "SHIFT" => Hotkeys.ModShift,
                "WIN" => Hotkeys.ModWin,
                _ => 0u,
            };
            if (bit == 0 || (modifiers & bit) != 0)
            {
                return false;
            }
            modifiers |= bit;
        }
        var name = parts[^1];
        if (name.Length == 1 && char.IsAsciiDigit(name[0]))
        {
            name = "D" + name;
        }
        // 数字だけの名前(「65」)は Enum.TryParse が値として読んでしまうので先に外す
        if (name.Length == 0 || name.All(char.IsAsciiDigit) || !Enum.TryParse<Key>(name, ignoreCase: true, out var key) || !Enum.IsDefined(key)
            || key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
        {
            modifiers = 0;
            return false;
        }
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0)
        {
            modifiers = 0;
            return false;
        }
        return true;
    }
}
