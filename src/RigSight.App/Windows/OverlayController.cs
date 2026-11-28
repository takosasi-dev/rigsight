// オーバーレイの窓の出し入れとプリセットの切り替えの窓口(トレイ・ホットキー・設定の画面が呼ぶ)。
// 出している間だけ値・設定・アラートの知らせとモニタの構成の変化を受け、隠している間は何も描かない。
// 今のプリセットの行が 0 行なら出さない(呼び側が通知する)。
using Microsoft.Win32;
using RigSight.App.Services;
using RigSight.Core.Alerts;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.App.Windows;

public sealed class OverlayController(AppServices services)
{
    private readonly AppServices _services = services;
    private OverlayWindow? _window;
    private bool _subscribed;
    private int _shownPreset = -1;

    /// <summary>今、オーバーレイを出しているか。</summary>
    public bool IsVisible { get; private set; }

    /// <summary>今のプリセットに出す行が1つでもあるか(0 行なら出さず、トレイのメニューは灰色にする)。</summary>
    public bool HasRows => ActivePreset is { Rows.Count: > 0 };

    /// <summary>出した・隠した・プリセットを替えた。</summary>
    public event Action? Changed;

    private int ActiveIndex => Math.Clamp(_services.Settings.Overlay.ActivePreset, 0, Math.Max(0, _services.Settings.Overlay.Presets.Count - 1));

    private OverlayPreset? ActivePreset => _services.Settings.Overlay.Presets.Count == 0 ? null : _services.Settings.Overlay.Presets[ActiveIndex];

    /// <summary>表示を切り替える。出す行が無いときは出さずに false を返す(呼び側が通知する)。</summary>
    public bool Toggle()
    {
        if (IsVisible)
        {
            Hide();
            return true;
        }
        if (ActivePreset is not { Rows.Count: > 0 } preset)
        {
            return false;
        }
        _window ??= new OverlayWindow(_services);
        Subscribe();
        _window.Apply(preset);
        _shownPreset = ActiveIndex;
        _window.ShowOverlay();
        IsVisible = true;
        Changed?.Invoke();
        return true;
    }

    public void Hide()
    {
        Unsubscribe();
        _window?.HideOverlay();
        IsVisible = false;
        Changed?.Invoke();
    }

    /// <summary>次のプリセットへ(最後の次は最初)。</summary>
    public void NextPreset() => SelectPreset((_services.Settings.Overlay.ActivePreset + 1) % Math.Max(1, _services.Settings.Overlay.Presets.Count));

    /// <summary>プリセットを替えて保存する。出していれば、設定の知らせで当て直して名前を 2 秒出す(FR-83)。</summary>
    public void SelectPreset(int index)
    {
        var overlay = _services.Settings.Overlay;
        if (overlay.Presets.Count == 0)
        {
            return;
        }
        overlay.ActivePreset = Math.Clamp(index, 0, overlay.Presets.Count - 1);
        _services.Commit();
        Changed?.Invoke();
    }

    /// <summary>アプリの終了のときに呼ぶ。</summary>
    public void Close()
    {
        Unsubscribe();
        _window?.Close();
        _window = null;
        IsVisible = false;
    }

    private void Subscribe()
    {
        if (_subscribed)
        {
            return;
        }
        _subscribed = true;
        _services.UiSample += OnSample;
        _services.SettingsChanged += OnSettingsChanged;
        _services.AlertFired += OnAlertFired;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
        {
            return;
        }
        _subscribed = false;
        _services.UiSample -= OnSample;
        _services.SettingsChanged -= OnSettingsChanged;
        _services.AlertFired -= OnAlertFired;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }

    private void OnSample(SampleBatch batch) => _window?.View.OnSample(batch);

    private void OnAlertFired(AlertFiring firing) => _window?.View.ShowAlert(firing);

    private void OnSettingsChanged()
    {
        if (_window is null)
        {
            return;
        }
        if (ActivePreset is { Rows.Count: > 0 } preset)
        {
            _window.Apply(preset);
            // 設定の画面・トレイ・ホットキーのどれで替えても、ここで名前を出す
            if (_shownPreset != ActiveIndex)
            {
                _shownPreset = ActiveIndex;
                _window.View.ShowPresetName(preset.Name);
            }
        }
        else
        {
            Hide();
        }
    }

    /// <summary>モニタの構成が変わった(別のスレッドから来ることがある)。UI のスレッドで置き直す。</summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _window?.Dispatcher.BeginInvoke(() => _window?.Place(force: true));
}
