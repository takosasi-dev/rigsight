// 設定の「このソフトについて」(FR-48): 版、リポジトリの URL(「コピー」でクリップボードへ。ブラウザは開かない)、
// exe のフォルダの THIRD-PARTY-NOTICES.md の内容。ファイルが無ければその旨を出す。
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Services;

namespace RigSight.App.Pages.Settings;

internal sealed class AboutView : Grid
{
    public const string RepositoryUrl = "https://github.com/takosasi-dev/rigsight";
    public const string NoticesFile = "THIRD-PARTY-NOTICES.md";

    public AboutView()
    {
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

        var head = Ui.Text(NoticesFile);
        head.Margin = new Thickness(0, 0, 0, 8);
        SetRow(head, 2);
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
        SetRow(body, 3);
        Children.Add(Ui.Id(body, "Settings.Notices"));
    }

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
