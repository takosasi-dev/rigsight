// トレイ(TRAY-01・FR-34〜FR-36・D-12): 値を描いたアイコン、4 行のツールチップ、8 項目のメニュー、通知(INotifier)。
// アイコンの作り直しは 1 秒に1回まで・変わった時だけで、古いハンドルは必ず DestroyIcon で消す(E-21)。
// エクスプローラーの再起動の合図は H.NotifyIcon が受けてアイコンを出し直す。昇格したプロセスに届くようフィルタを開ける。
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using RigSight.App.Native;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.App.Windows;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Log;
using RigSight.Core.Model;

namespace RigSight.App.Tray;

public sealed class TrayHost : INotifier, IDisposable
{
    // 1 秒に1回まで(FR-34)。取得の届く時刻の揺れで 1000 ms 間隔の値を1つおきに捨てないよう、少し短く取る
    private static readonly TimeSpan MinRedraw = TimeSpan.FromMilliseconds(900);
    private static readonly (string Label, string Role)[] TooltipRows =
    [
        ("CPU 温度", RoleIds.CpuTemperature),
        ("CPU 使用率", RoleIds.CpuLoad),
        ("GPU 温度", RoleIds.GpuTemperature),
        ("GPU 使用率", RoleIds.GpuLoad),
    ];

    private readonly AppServices _services;
    private readonly OverlayController _overlay;
    private readonly MiniController _mini;
    private readonly TaskbarIcon _icon;
    private readonly Stopwatch _sinceRedraw = new();
    private readonly MenuItem _miniItem, _overlayItem, _presetsItem, _sessionItem, _logItem;
    private nint _hicon;
    private (string Text, int Px, Brush Background, Brush Ink)? _drawn;
    private Action? _pendingClick;
    private bool _disposed;

    public TrayHost(AppServices services, ShellController shell, OverlayController overlay, MiniController mini, Action exit)
    {
        _services = services;
        _overlay = overlay;
        _mini = mini;

        var menu = new ContextMenu();
        MenuItem Add(string header, Action click)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => click();
            menu.Items.Add(item);
            return item;
        }
        Add("メイン画面を開く", () => shell.ShowMain());
        _miniItem = Add("", mini.Toggle);
        _overlayItem = Add("", () =>
        {
            if (!overlay.Toggle())
            {
                services.Notify("RigSight", "オーバーレイに出す行がありません");
            }
        });
        _presetsItem = Add("オーバーレイのプリセット", () => { });
        _sessionItem = Add("", services.ToggleSession);
        _logItem = Add("", () => services.LogWriter.Paused = !services.LogWriter.Paused);
        Add("設定", () => shell.ShowMain(PageId.Settings));
        Add("終了", exit);
        menu.Opened += (_, _) => RefreshMenu();
        RefreshMenu();

        _icon = new TaskbarIcon
        {
            // Windows はアイコンの GUID を exe のパスに結び付けるので、パスごとの GUID にする(置き場所を変えても出る)
            Id = TrayIcon.CreateUniqueGuidForProcessPath("RigSight.Tray"),
            ToolTipText = "RigSight",
            ContextMenu = menu,
        };
        _icon.TrayMouseDoubleClick += (_, _) => shell.ShowMain();
        _icon.TrayBalloonTipClicked += (_, _) =>
        {
            var click = _pendingClick;
            _pendingClick = null;
            click?.Invoke();
        };
        Update(services.Hub.Latest);
        // 既定の true は Efficiency Mode(処理を絞る)になる。取得が遅れるので使わない
        _icon.ForceCreate(enablesEfficiencyMode: false);
        AllowTaskbarCreated();
        services.UiSample += OnSample;
    }

    // ---- 通知 ----

    public void Notify(string title, string body, Action? onClick = null)
    {
        // 新しい通知は前の通知を置き換えるので、押した時の処理も最新の1つだけを覚える
        _pendingClick = onClick;
        try
        {
            _icon.ShowNotification(title, body);
        }
        catch (InvalidOperationException ex)
        {
            _services.Log.Warning(ex, "トレイの通知を出せませんでした: {Title}", title);
        }
    }

    // ---- アイコンとツールチップ ----

    private void OnSample(SampleBatch batch)
    {
        if (_drawn is not null && _sinceRedraw.Elapsed < MinRedraw)
        {
            return;
        }
        Update(batch);
    }

    private void Update(SampleBatch? batch)
    {
        _sinceRedraw.Restart();
        var text = TrayIconText.Compose(_services.Value(_services.Settings.Tray.Sensor ?? RoleIds.CpuTemperature, batch));
        var px = TrayIconText.IconPx(System.Windows.Forms.SystemInformation.SmallIconSize.Width);
        var app = Application.Current;
        if (app.TryFindResource(_services.Alerts.AnyFiring ? "Brush.Danger" : "Brush.Temp") is Brush background
            && app.TryFindResource("Brush.Tray.Ink") is Brush ink)
        {
            var state = (text, px, background, ink);
            if (_drawn != state)
            {
                var next = TrayIconRenderer.Render(text, px, background, ink, SystemFonts.MessageFontFamily);
                _icon.Icon = System.Drawing.Icon.FromHandle(next);
                DestroyCurrentIcon();
                _hicon = next;
                _drawn = state;
            }
        }
        var tooltip = TooltipText.Compose(TooltipRows.Select(r => (r.Label, Format(r.Role, batch))));
        if (_icon.ToolTipText != tooltip)
        {
            _icon.ToolTipText = tooltip;
        }
    }

    private string Format(string role, SampleBatch? batch)
    {
        var catalog = _services.Catalog;
        return catalog.Resolve(role) is { } key && catalog.Find(key) is { } info
            ? ValueFormat.FormatWithUnit(info.Kind, _services.Value(key, batch))
            : ValueFormat.NoValue;
    }

    private void DestroyCurrentIcon()
    {
        if (_hicon != 0 && !TrayNative.DestroyIcon(_hicon))
        {
            _services.Log.Warning("トレイの古いアイコンを消せませんでした(エラー {Error})", System.Runtime.InteropServices.Marshal.GetLastPInvokeError());
        }
        _hicon = 0;
    }

    /// <summary>D-12: H.NotifyIcon のメッセージのウィンドウに、非昇格のエクスプローラーからの TaskbarCreated を通す。</summary>
    private void AllowTaskbarCreated()
    {
        var hwnd = _icon.TrayIcon.MessageWindow.Handle;
        if (hwnd == 0)
        {
            _services.Log.Error("トレイのメッセージのウィンドウが無いため、エクスプローラーの再起動の合図を受けられません");
            return;
        }
        var (message, ok, error) = TrayNative.AllowTaskbarCreated(hwnd);
        if (ok)
        {
            _services.Log.Information("トレイの復帰の合図(TaskbarCreated {Message})を通しました", message);
        }
        else
        {
            _services.Log.Error("トレイの復帰の合図を通せませんでした(TaskbarCreated {Message}、エラー {Error})", message, error);
        }
    }

    // ---- メニュー ----

    private void RefreshMenu()
    {
        _miniItem.Header = _mini.IsVisible ? "小窓 非表示" : "小窓 表示";
        _overlayItem.Header = _overlay.IsVisible ? "オーバーレイ 非表示" : "オーバーレイ 表示";
        _overlayItem.IsEnabled = _overlay.HasRows || _overlay.IsVisible;
        _sessionItem.Header = _services.Sessions.Active is null ? "セッションを始める" : "セッションを終える";
        _logItem.Header = _services.LogWriter.Paused ? "ログ 再開" : "ログ 一時停止";
        _logItem.IsEnabled = _services.LogWriter.State.Kind != LogStateKind.Disabled;

        _presetsItem.Items.Clear();
        var overlay = _services.Settings.Overlay;
        for (var i = 0; i < overlay.Presets.Count; i++)
        {
            var index = i;
            var item = new MenuItem { Header = overlay.Presets[i].Name, IsCheckable = false, IsChecked = i == overlay.ActivePreset };
            item.Click += (_, _) => _overlay.SelectPreset(index);
            _presetsItem.Items.Add(item);
        }
        _presetsItem.IsEnabled = overlay.Presets.Count > 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _services.UiSample -= OnSample;
        _icon.Dispose();
        DestroyCurrentIcon();
    }
}

/// <summary>ツールチップの文(純粋な関数)。</summary>
internal static class TooltipText
{
    /// <summary>標準のツールチップに入る長さ(FR-35)。</summary>
    public const int MaxLength = 127;

    /// <summary>「CPU 温度 65.2 °C」の行を改行でつなぎ、127 文字に収める。</summary>
    internal static string Compose(IEnumerable<(string Label, string Value)> rows)
    {
        var text = string.Join("\n", rows.Select(r => r.Label + " " + r.Value));
        return text.Length <= MaxLength ? text : text[..MaxLength];
    }
}
