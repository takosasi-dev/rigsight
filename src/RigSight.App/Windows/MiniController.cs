// 小窓の出し入れの窓口(トレイ・ホットキー・小窓の閉じるボタンが呼ぶ)。
// 出している間だけ値・設定・一覧の知らせを受ける。隠す・閉じるときに位置を覚える。
using RigSight.App.Services;
using RigSight.Core.Model;

namespace RigSight.App.Windows;

public sealed class MiniController(AppServices services)
{
    private readonly AppServices _services = services;
    private MiniWindow? _window;
    private bool _subscribed;

    public bool IsVisible { get; private set; }

    /// <summary>出した・隠した。</summary>
    public event Action? Changed;

    /// <summary>「センサーを選ぶ」が押された(呼び側が設定のページの小窓の分類を開く)。</summary>
    public event Action? SettingsRequested;

    public void Toggle()
    {
        if (IsVisible)
        {
            Unsubscribe();
            _window?.SavePosition();
            _window?.Hide();
            IsVisible = false;
        }
        else
        {
            _window ??= new MiniWindow(_services, this);
            Subscribe();
            _window.ApplySettings();
            _window.OnSample(_services.Hub.Latest);
            _window.PlaceAndShow();
            IsVisible = true;
        }
        Changed?.Invoke();
    }

    public void RequestSettings() => SettingsRequested?.Invoke();

    /// <summary>アプリの終了のときに呼ぶ。位置を覚えて閉じる。</summary>
    public void Close()
    {
        Unsubscribe();
        if (_window is { } w)
        {
            if (IsVisible)
            {
                w.SavePosition();
            }
            w.CloseForReal();
        }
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
        _services.CatalogChanged += OnSettingsChanged;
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
        _services.CatalogChanged -= OnSettingsChanged;
    }

    private void OnSample(SampleBatch batch) => _window?.OnSample(batch);

    private void OnSettingsChanged()
    {
        _window?.ApplySettings();
        _window?.OnSample(_services.Hub.Latest);
    }
}
