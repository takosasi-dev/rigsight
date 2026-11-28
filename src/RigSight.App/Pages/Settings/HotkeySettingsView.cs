// 設定の「ホットキー」: 5つの組み合わせ(9.9)を、押して決める入力欄で変える。修飾キー(Ctrl・Alt・Win)なしは受け付けない。
// 登録に失敗している物は、その欄の下に赤字で「<組み合わせ> は他のアプリが使っています」(FR-45)。成否は常駐の担当から受け取る。
// Tab は握らない(キーボードで次の欄へ移れるように)。押した組み合わせは Enter か欄を離れた時に決まる。Esc は戻す、Delete は「なし」。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings;

internal sealed class HotkeySettingsView : ScrollViewer
{
    private sealed record Slot(string Name, string Label, Func<HotkeySettings, string> Get, Action<HotkeySettings, string> Put);

    private static readonly Slot[] Slots =
    [
        new(nameof(HotkeySettings.OverlayToggle), "オーバーレイの表示切替", h => h.OverlayToggle, (h, v) => h.OverlayToggle = v),
        new(nameof(HotkeySettings.MiniToggle), "小窓の表示切替", h => h.MiniToggle, (h, v) => h.MiniToggle = v),
        new(nameof(HotkeySettings.SessionToggle), "セッションの開始 / 終了", h => h.SessionToggle, (h, v) => h.SessionToggle = v),
        new(nameof(HotkeySettings.Marker), "今の時刻に目印", h => h.Marker, (h, v) => h.Marker = v),
        new(nameof(HotkeySettings.OverlayNextPreset), "オーバーレイの次のプリセット", h => h.OverlayNextPreset, (h, v) => h.OverlayNextPreset = v),
    ];

    private readonly SettingsContext _c;
    private readonly Func<IReadOnlyCollection<string>>? _failures;
    private readonly Action<bool>? _capturing;
    private readonly Dictionary<string, TextBlock> _errors = [];

    public HotkeySettingsView(SettingsContext c, Func<IReadOnlyCollection<string>>? failures, Action<bool>? capturing = null)
    {
        _c = c;
        _failures = failures;
        _capturing = capturing;
        // 欄にフォーカスがあるままページを離れても、止めたホットキーを必ず戻す
        Unloaded += (_, _) => _capturing?.Invoke(false);
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var hint = Ui.Caption("欄を選んでから、Ctrl・Alt・Win のどれかと一緒にキーを押し、Enter を押すか別の欄へ移ると決まります。Esc で戻す、Delete で「なし」にします。欄を選んでいる間は、ホットキーは働きません");
        hint.Margin = new Thickness(0, 0, 0, 16);
        panel.Children.Add(hint);
        foreach (var slot in Slots)
        {
            var error = Ui.Error();
            Ui.Id(error, $"Settings.Hotkey.{slot.Name}.Error");
            _errors[slot.Name] = error;
            panel.Children.Add(Ui.Field(slot.Label, Capture(slot, error), error: error));
        }
        Content = panel;
        ShowFailures();
    }

    private TextBox Capture(Slot slot, TextBlock error)
    {
        var box = new TextBox
        {
            Text = Shown(slot.Get(_c.Settings.Hotkeys)),
            Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
        };
        Ui.Id(box, $"Settings.Hotkey.{slot.Name}");
        System.Windows.Automation.AutomationProperties.SetName(box, slot.Label);
        InputMethod.SetIsInputMethodEnabled(box, false);
        // 押した組み合わせは、欄を離れるか Enter を押すまで決めない(押すたびに登録すると、途中の組み合わせを横取りしてしまう)
        string? pending = null;
        void Decide()
        {
            if (pending is not { } text)
            {
                return;
            }
            pending = null;
            var before = slot.Get(_c.Settings.Hotkeys);
            if (text == before)
            {
                return;
            }
            slot.Put(_c.Settings.Hotkeys, text);
            if (!_c.Commit())
            {
                slot.Put(_c.Settings.Hotkeys, before);
            }
            box.Text = Shown(slot.Get(_c.Settings.Hotkeys));
        }
        box.GotKeyboardFocus += (_, _) => _capturing?.Invoke(true);
        box.LostKeyboardFocus += (_, _) =>
        {
            Decide();
            _capturing?.Invoke(false);
            ShowFailures();
        };
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key switch
            {
                Key.System => e.SystemKey,
                Key.ImeProcessed => e.ImeProcessedKey,
                _ => e.Key,
            };
            var modifiers = Keyboard.Modifiers;
            // Tab(次の欄へ)と Alt+F4(窓を閉じる)は握らない
            if ((key == Key.Tab && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0) || (key == Key.F4 && modifiers == ModifierKeys.Alt))
            {
                return;
            }
            e.Handled = true;
            if (modifiers == ModifierKeys.None && key == Key.Escape)
            {
                pending = null;
                box.Text = Shown(slot.Get(_c.Settings.Hotkeys));
                Ui.Show(error, null);
                return;
            }
            if (modifiers == ModifierKeys.None && key is Key.Enter or Key.Return)
            {
                Decide();
                return;
            }
            if (modifiers == ModifierKeys.None && key is Key.Delete or Key.Back)
            {
                pending = "";
                box.Text = Shown("");
                Ui.Show(error, null);
                return;
            }
            if (HotkeyText.Format(modifiers, key) is not { } text)
            {
                return;
            }
            if (Slots.FirstOrDefault(o => o != slot && o.Get(_c.Settings.Hotkeys) == text) is { } other)
            {
                Ui.Show(error, $"{text} は「{other.Label}」に使っています");
                return;
            }
            Ui.Show(error, null);
            pending = text;
            box.Text = text;
        };
        return box;
    }

    private static string Shown(string combo) => string.IsNullOrWhiteSpace(combo) ? "(なし)" : combo;

    /// <summary>登録に失敗している組み合わせを赤字で出す(名前は HotkeySettings のプロパティ名。大文字小文字は見ない)。</summary>
    private void ShowFailures()
    {
        var failed = _failures?.Invoke() ?? [];
        foreach (var slot in Slots)
        {
            var hit = failed.Any(f => string.Equals(f, slot.Name, StringComparison.OrdinalIgnoreCase));
            if (hit)
            {
                Ui.Show(_errors[slot.Name], $"{slot.Get(_c.Settings.Hotkeys)} は他のアプリが使っています");
            }
            else if (_errors[slot.Name].Text.EndsWith("は他のアプリが使っています", StringComparison.Ordinal))
            {
                Ui.Show(_errors[slot.Name], null);
            }
        }
    }
}
