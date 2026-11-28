// メインウィンドウと部品(AppServices)をつなぐ: ページの生成、上部の帯、ステータスバー、スキンの反映、位置の保存。
// ウィンドウを表示するかどうかは呼び側が決める(--tray で起動したときは作るだけで出さない)。
using System.Globalization;
using System.Windows;
using RigSight.App.Pages;
using RigSight.App.Services;
using RigSight.App.Themes;
using RigSight.Core.Layout;
using RigSight.Core.Log;
using RigSight.Core.Model;
using RigSight.Core.Sampling;

namespace RigSight.App.Shell;

/// <summary>設定のページの分類(画面設計書 7.7)。移動のときの arg に渡す。</summary>
public enum SettingsSection { General, SamplingAndLog, Skin, TrayAndAutoStart, Hotkeys, Mini, Overlay, SessionsAndDiagnosis, Energy, ConfigChanges, About, Remote }

/// <summary>履歴のページを、この範囲で開く(セッションの「履歴のグラフで見る」)。</summary>
public sealed record HistoryRequest(DateTime FromUtc, DateTime ToUtc);

public sealed class ShellController
{
    public const string PawnIoUrl = "https://pawnio.eu/";

    private readonly AppServices _services;
    private SamplingHealth? _health;
    private LogState _logState;
    private bool _logStopNotified;

    public ShellController(AppServices services)
    {
        _services = services;
        _logState = services.LogWriter.State;
        Window = new MainWindow(CreatePage);

        services.UiSample += OnSample;
        services.CatalogChanged += OnCatalogChanged;
        services.SettingsChanged += OnSettingsChanged;
        services.StaticChanged += UpdateBanners;
        services.PowerChanged += () => UpdateStatus(services.Hub.Latest);
        services.HealthChanged += h =>
        {
            _health = h;
            UpdateStatus(services.Hub.Latest);
        };
        services.LogStateChanged += OnLogState;
        services.AlertFired += f =>
        {
            if (f.Notify)
            {
                var device = services.Catalog.Find(f.Key)?.Device;
                services.Notify(f.Title, f.Body, () => ShowMain(device is { } d ? PageInfo.ForDevice(d) : PageId.Alerts));
            }
        };
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
            {
                ApplySkin();
            }
        };

        ApplySkin();
        RestorePlacement();
        Window.Go(PageId.Dashboard);
        UpdateBanners();
        UpdateStatus(services.Hub.Latest);
    }

    public MainWindow Window { get; }

    /// <summary>メイン画面を前に出す。page を渡すとそのページへ移る。</summary>
    public void ShowMain(PageId? page = null, object? arg = null)
    {
        if (page is { } p)
        {
            Window.Go(p, arg);
        }
        if (!Window.IsVisible)
        {
            Window.Show();
        }
        if (Window.WindowState == WindowState.Minimized)
        {
            Window.WindowState = WindowState.Normal;
        }
        if (!Window.Activate() || !Window.IsActive)
        {
            // 別のプロセス(2回目の起動・通知)から呼ばれると、Windows が前面に出すのを止めることがある。
            // 一度だけ最前面にして戻すと、ほかの窓の上には出る
            Window.Topmost = true;
            Window.Topmost = false;
        }
    }

    /// <summary>今の位置と大きさを設定に覚える(終了の前・隠す前に呼ぶ)。</summary>
    public void SavePlacement()
    {
        var w = _services.Settings.Window;
        w.Maximized = Window.WindowState == WindowState.Maximized;
        var bounds = Window.WindowState == WindowState.Normal ? new Rect(Window.Left, Window.Top, Window.Width, Window.Height) : Window.RestoreBounds;
        if (!bounds.IsEmpty && double.IsFinite(bounds.Left) && double.IsFinite(bounds.Width))
        {
            (w.Left, w.Top, w.Width, w.Height) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        }
        _services.Commit();
    }

    private void RestorePlacement()
    {
        var w = _services.Settings.Window;
        var width = Math.Max(Window.MinWidth, w.Width);
        var height = Math.Max(Window.MinHeight, w.Height);
        var rect = Placement.MainWindow(w.Left, w.Top, width, height, Monitors.WorkAreasDip());
        Window.WindowStartupLocation = WindowStartupLocation.Manual;
        (Window.Left, Window.Top, Window.Width, Window.Height) = (rect.X, rect.Y, rect.Width, rect.Height);
        if (w.Maximized)
        {
            Window.WindowState = WindowState.Maximized;
        }
    }

    private FrameworkElement CreatePage(PageId id) => id switch
    {
        PageId.Dashboard => new DashboardPage(_services, Window),
        PageId.Topology => new TopologyPage(_services, Window),
        PageId.History => new HistoryPage(_services, Window),
        PageId.Alerts => new AlertsPage(_services, Window),
        PageId.Sessions => new SessionsPage(_services, Window),
        PageId.Settings => new SettingsPage(_services, Window),
        _ => new DetailPage(_services, Window, PageInfo.Device(id) ?? DeviceKind.Cpu),
    };

    private void ApplySkin() => SkinManager.Apply(_services.Settings.Skin, _services.Settings.Mode);

    private void OnSample(SampleBatch batch)
    {
        Window.OnSample(batch);
        UpdateStatus(batch);
    }

    private void OnCatalogChanged()
    {
        Window.OnCatalogChanged();
        UpdateBanners();
    }

    private void OnSettingsChanged()
    {
        if (SkinManager.Current.Id != _services.Settings.Skin || SkinManager.Current.Mode != _services.Settings.Mode)
        {
            ApplySkin();
        }
        UpdateStatus(_services.Hub.Latest);
    }

    private void OnLogState(LogState state)
    {
        _logState = state;
        if (state.Kind == LogStateKind.Stopped)
        {
            Window.SetBanner("log", new BannerItem("log", $"ログ停止({state.Reason})", isNote: true));
            if (!_logStopNotified)
            {
                _logStopNotified = true;
                _services.Notify("RigSight", $"ログ停止({state.Reason})");
            }
        }
        else
        {
            _logStopNotified = false;
            Window.SetBanner("log", null);
        }
        UpdateStatus(_services.Hub.Latest);
    }

    private void UpdateBanners()
    {
        Window.SetBanner("pawnio", _services.StaticLoaded && !_services.PawnIo.Installed
            ? new BannerItem("pawnio", $"PawnIO が入っていないため、CPU 温度とマザーボードのセンサーの一部が取れません  配布元: {PawnIoUrl}", isNote: true,
                "コピー", () => Clipboard.SetText(PawnIoUrl))
            : null);

        var hasSensors = _services.Hub.Sensors.Count > 0;
        Window.SetBanner("representatives", hasSensors && !_services.Catalog.AnyRepresentativeAssigned
            ? new BannerItem("representatives", "代表センサーを選んでください", isNote: false, "選ぶ", () => Window.Go(PageId.Cpu))
            : null);
    }

    private void UpdateStatus(SampleBatch? batch)
    {
        var interval = string.Create(CultureInfo.InvariantCulture, $"取得間隔 {_services.EffectiveIntervalMs} ms");
        if (_services.Power is { HasBattery: true, Line: PowerLine.Battery })
        {
            interval += "(バッテリー)";
        }
        var last = batch is null
            ? "最後の取得 —"
            : "最後の取得 " + batch.UtcAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        var log = _logState.Kind switch
        {
            LogStateKind.Running => "ログ 記録中",
            LogStateKind.Paused => "ログ 一時停止",
            LogStateKind.Disabled => "ログ 無効",
            _ => "ログ 停止",
        };
        Window.SetStatus(interval, last, log, _health is { Late: true } h ? h.Message : "");
    }
}
