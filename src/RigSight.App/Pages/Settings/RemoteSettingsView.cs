// 設定の「スマホで見る」: 同じネットワークのスマホや PC のブラウザーから今の値を読む画面の、オン・オフ(既定オフ)・ポート・
// 開く URL(LAN のアドレスごとに 1 行とコピー)・合言葉の作り直し・状態(待ち受け中 / 止まっている / 始められなかった理由)。
// 見られる範囲・URL の扱い・ファイアウォールの確認・暗号化されていない事の説明は必ず出す。
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Net;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings;

internal sealed class RemoteSettingsView : ScrollViewer
{
    public const string SwitchText = "同じネットワークのスマホや PC から見る";
    public static readonly string[] Notes =
    [
        "同じネットワーク(家の Wi-Fi など)の中からだけ見られます。見られるのは今の値だけで、設定の変更や操作はできません。",
        "URL を知っている人は誰でも値を見られます。URL を人に教えないでください。",
        "初めてオンにした時に、Windows のファイアウォールの確認が出ます。「プライベート ネットワーク」だけを許可してください。",
        "通信は暗号化されていません。",
    ];
    public const string RegenerateText = "合言葉を作り直す";
    public const string RegenerateHint = "作り直すと、前の URL は使えなくなります";
    public const string NoAddress = "この PC の LAN のアドレスが見つかりません";
    public const string NotListening = "待ち受けを始められなかったため、開けません";

    private readonly LanService _lan;
    private readonly TextBlock _status;
    private readonly StackPanel _urls = new();
    private readonly TextBlock _urlError = Ui.Error();

    public RemoteSettingsView(LanService lan)
    {
        _lan = lan;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var s = lan.Settings;

        var switchError = Ui.Error();
        CheckBox? toggle = null;
        toggle = Ui.Switch(SwitchText, s.Enabled, on =>
        {
            var ok = lan.SetEnabled(on);
            toggle!.IsChecked = lan.Settings.Enabled;
            Ui.Show(switchError, ok ? null : "保存できませんでした");
        }, "Settings.RemoteEnabled");
        _status = Ui.Id(Ui.Text(""), "Settings.RemoteStatus");
        _status.Margin = new Thickness(0, 8, 0, 0);
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        head.Children.Add(toggle);
        head.Children.Add(_status);
        head.Children.Add(switchError);
        panel.Children.Add(head);

        var notes = new StackPanel();
        foreach (var line in Notes)
        {
            var t = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Note.Text");
            notes.Children.Add(t);
        }
        var band = new Border { Child = notes, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 20) };
        band.SetResourceReference(StyleProperty, "Style.Banner.Note");
        panel.Children.Add(Ui.Id(band, "Settings.RemoteNotes"));

        var portError = Ui.Error();
        var port = Ui.IntBox("Settings.RemotePort", s.Port, RemoteSettings.MinPort, RemoteSettings.MaxPort, v =>
        {
            var ok = lan.SetPort(v);
            Ui.Show(portError, ok ? null : "保存できませんでした");
            return ok;
        });
        panel.Children.Add(Ui.Field($"ポート({RemoteSettings.MinPort}〜{RemoteSettings.MaxPort})", port, "変えると、開く URL も変わります", portError));

        panel.Children.Add(Ui.Field("開く URL", Ui.Id(_urls, "Settings.RemoteUrls"), "スマホや PC のブラウザーで開きます", _urlError));

        var regenerateError = Ui.Error();
        var regenerate = new Button { Content = RegenerateText, HorizontalAlignment = HorizontalAlignment.Left };
        Ui.Styled(Ui.Id(regenerate, "Settings.RemoteRegenerate"), "Style.Button.Small");
        regenerate.Click += (_, _) => Ui.Show(regenerateError, lan.RegenerateToken() ? null : "保存できませんでした");
        panel.Children.Add(Ui.Field("合言葉", regenerate, RegenerateHint, regenerateError));

        Content = panel;
        // 撮影は窓を出さず Loaded が来ないことがあるので、今の状態は作る時に描いておく
        Refresh();
        Loaded += (_, _) =>
        {
            lan.Changed -= Refresh;
            lan.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => lan.Changed -= Refresh;
    }

    /// <summary>状態の 1 行と色のトークン。</summary>
    internal static (string Text, string Brush) StatusText(LanState state, int port, string? error) => state switch
    {
        LanState.Listening => ($"待ち受けています(ポート {port})", "Brush.Accent"),
        LanState.Failed => ("始められませんでした: " + (error ?? "理由が分かりません"), "Brush.Danger"),
        _ => ("止まっています", "Brush.Sub"),
    };

    private void Refresh()
    {
        var (text, brush) = StatusText(_lan.State, _lan.Settings.Port, _lan.Error);
        _status.Text = text;
        _status.SetResourceReference(TextBlock.ForegroundProperty, brush);

        _urls.Children.Clear();
        if (_lan.State != LanState.Listening)
        {
            _urls.Children.Add(Sub(_lan.State == LanState.Failed ? NotListening : "オンにすると出ます"));
            return;
        }
        var urls = _lan.Urls();
        if (urls.Count == 0)
        {
            _urls.Children.Add(Sub(NoAddress));
        }
        foreach (var url in urls)
        {
            var address = Ui.Text(url, "Style.Text.Table");
            address.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Mono");
            address.TextWrapping = TextWrapping.Wrap;
            var copy = new Button { Content = "コピー" };
            Ui.Styled(Ui.Id(copy, "Settings.RemoteCopy"), "Style.Button.Small");
            System.Windows.Automation.AutomationProperties.SetName(copy, "URL をコピー");
            copy.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(url);
                    Ui.Show(_urlError, null);
                }
                catch (ExternalException ex)
                {
                    Ui.Show(_urlError, ex.Message.Split('\r', '\n')[0]);
                }
            };
            // URL のすぐ右にコピーを置く(幅が足りなければ URL が折り返す)
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true, HorizontalAlignment = HorizontalAlignment.Left };
            DockPanel.SetDock(copy, Dock.Right);
            copy.Margin = new Thickness(8, 0, 0, 0);
            copy.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(copy);
            row.Children.Add(address);
            _urls.Children.Add(row);
        }
    }

    private static TextBlock Sub(string text)
    {
        var t = Ui.Text(text);
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Sub");
        return t;
    }
}
