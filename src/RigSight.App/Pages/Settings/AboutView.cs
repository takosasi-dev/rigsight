// 設定の「このソフトについて」(FR-48): 版、リポジトリの URL(「コピー」でクリップボードへ)、新しい版の確認(取得元があるときだけ)、
// exe のフォルダの THIRD-PARTY-NOTICES.md の内容。ファイルが無ければその旨を出す。
// 新しい版の確認: 1 日 1 回の切り替え(既定オフ)・「今すぐ確認」・結果・「リリースのページを開く」。
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Net;
using RigSight.App.Services;
using RigSight.Core.Update;

namespace RigSight.App.Pages.Settings;

internal sealed class AboutView : Grid
{
    public const string RepositoryUrl = "https://github.com/takosasi-dev/rigsight";
    public const string NoticesFile = "THIRD-PARTY-NOTICES.md";
    public const string DailyLabel = "新しい版を 1 日 1 回確認する(GitHub に接続します)";
    public const string UpdateHint = "オフでも「今すぐ確認」を押した時だけ接続します。送るのはソフトの名前と版だけで、何もダウンロードしません。";

    /// <summary>新しい版の確認(本番は AppHost が入れる。撮影は場面ごとに入れ直す)。null なら確認の UI を出さない。</summary>
    public static UpdateChecker? Updates { get; set; }

    private readonly UpdateChecker? _updates;
    private TextBlock? _status;
    private Button? _check;

    public AboutView() : this(Updates)
    {
    }

    internal AboutView(UpdateChecker? updates)
    {
        _updates = updates;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var version = Ui.Text("RigSight " + ImageExport.Version);
        Ui.Id(version, "Settings.Version");
        Children.Add(Ui.Field("版", version));

        var url = Ui.Text(RepositoryUrl, "Style.Text.Table");
        url.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Mono");
        var copy = new Button { Content = "コピー" };
        Ui.Styled(Ui.Id(copy, "Settings.CopyUrl"), "Style.Button.Small");
        var copyError = Ui.Error();
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(RepositoryUrl);
                Ui.Show(copyError, null);
            }
            catch (ExternalException ex)
            {
                Ui.Show(copyError, FirstLine(ex.Message));
            }
        };
        var repo = Ui.Field("リポジトリ", Ui.Row(url, copy), error: copyError);
        SetRow(repo, 1);
        Children.Add(repo);

        if (updates is not null)
        {
            var block = UpdateBlock(updates);
            SetRow(block, 2);
            Children.Add(block);
        }

        var head = Ui.Text(NoticesFile);
        head.Margin = new Thickness(0, 0, 0, 8);
        SetRow(head, 3);
        Children.Add(head);

        var (text, found) = ReadNotices();
        FrameworkElement body;
        if (found)
        {
            var box = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                AcceptsReturn = true,
            };
            box.SetResourceReference(Control.FontFamilyProperty, "Font.Mono");
            box.SetResourceReference(Control.FontSizeProperty, "Type.Caption");
            System.Windows.Automation.AutomationProperties.SetName(box, NoticesFile);
            body = box;
        }
        else
        {
            body = Ui.Text(text);
            body.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Sub");
        }
        SetRow(body, 4);
        Children.Add(Ui.Id(body, "Settings.Notices"));

        if (updates is not null)
        {
            // 撮影は窓を出さず Loaded が来ないことがあるので、今の状態は作る時に描いておく
            Loaded += (_, _) =>
            {
                updates.Changed -= Refresh;
                updates.Changed += Refresh;
                Refresh();
            };
            Unloaded += (_, _) => updates.Changed -= Refresh;
        }
    }

    // ---- 新しい版の確認 ----

    private StackPanel UpdateBlock(UpdateChecker updates)
    {
        var error = Ui.Error();
        CheckBox? daily = null;
        daily = Ui.Switch(DailyLabel, updates.CheckDaily, on =>
        {
            if (updates.SetCheckDaily(on))
            {
                Ui.Show(error, null);
            }
            else
            {
                daily!.IsChecked = !on;
                Ui.Show(error, "保存できませんでした");
            }
        }, "Settings.UpdateDaily");

        var check = _check = new Button { Content = "今すぐ確認" };
        Ui.Styled(Ui.Id(check, "Settings.UpdateCheck"), "Style.Button.Small");
        check.Click += (_, _) => updates.CheckNow();

        var open = new Button { Content = "リリースのページを開く" };
        Ui.Styled(Ui.Id(open, "Settings.UpdateOpen"), "Style.Button.Small");
        open.Click += (_, _) => Ui.Show(error, UpdateChecker.OpenReleasePage(updates.Last?.ReleaseUrl ?? ReleaseCheck.ReleasesPage, updates.Log));

        var status = _status = Ui.Text("");
        Ui.Id(status, "Settings.UpdateStatus");
        status.TextWrapping = TextWrapping.NoWrap;

        // 結果はボタンの右に並べ、幅が足りなければ次の行へ回す(下の THIRD-PARTY-NOTICES の高さを残す)
        var row = new WrapPanel();
        foreach (var item in new FrameworkElement[] { check, open, status })
        {
            item.Margin = new Thickness(0, 8, item == check ? 8 : 12, 0);
            item.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(item);
        }

        var panel = new StackPanel();
        panel.Children.Add(daily);
        panel.Children.Add(row);
        Refresh();
        return Ui.Field("新しい版の確認", panel, UpdateHint, error);
    }

    private void Refresh()
    {
        if (_updates is not { } u || _status is null || _check is null)
        {
            return;
        }
        _check.IsEnabled = !u.Checking;
        var (text, brush) = StatusText(u.Checking, u.Last);
        _status.Text = text;
        _status.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _status.SetResourceReference(TextBlock.ForegroundProperty, brush);
    }

    /// <summary>結果の文と色のトークン(まだ確かめていなければ空)。</summary>
    internal static (string Text, string Brush) StatusText(bool checking, ReleaseCheckResult? last) => (checking, last?.Status) switch
    {
        (true, _) => ("確認しています", "Brush.Sub"),
        (_, UpdateStatus.NewerAvailable) => ("新しい版があります: " + last!.LatestTag, "Brush.Accent"),
        (_, UpdateStatus.UpToDate) => ("最新です", "Brush.Text"),
        (_, UpdateStatus.Unknown) => ("確認できませんでした", "Brush.Sub"),
        _ => ("", "Brush.Text"),
    };

    private static (string Text, bool Found) ReadNotices()
    {
        var path = Path.Combine(AppContext.BaseDirectory, NoticesFile);
        if (!File.Exists(path))
        {
            return ($"このフォルダに {NoticesFile} がありません", false);
        }
        try
        {
            return (File.ReadAllText(path), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ($"{NoticesFile} を読めませんでした({FirstLine(ex.Message)})", false);
        }
    }

    private static string FirstLine(string text)
    {
        var i = text.IndexOfAny(['\r', '\n']);
        return i < 0 ? text : text[..i];
    }
}
