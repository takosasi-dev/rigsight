// 自分の画面の要素を PNG にして保存する(FR-94)。大きさは画面の 2 倍で、右下に版と書き出した日時を入れる。
// 保存先は保存のダイアログで選んだ場所だけ。書けなければ理由を出して、もう一度ダイアログを開く(E-50)。
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace RigSight.App.Services;

public static class ImageExport
{
    public static string Version { get; } =
        typeof(ImageExport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>要素を 2 倍の大きさの画像にする。地はスキンの地の色で塗る。</summary>
    public static BitmapSource Render(FrameworkElement element, DateTime nowUtc)
    {
        const double scale = 2;
        var width = Math.Max(1, element.ActualWidth);
        var height = Math.Max(1, element.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var background = element.TryFindResource("Brush.Bg") as Brush ?? SystemColors.WindowBrush;
            dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, width, height));

            var stamp = $"RigSight {Version} ・ {nowUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture)}";
            var text = new FormattedText(stamp, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(element.TryFindResource("Font.Body") as FontFamily ?? SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                element.TryFindResource("Type.Small") is double size ? size : 11,
                element.TryFindResource("Brush.Sub") as Brush ?? SystemColors.GrayTextBrush, 1.0);
            dc.DrawRectangle(background, null, new Rect(width - text.Width - 12, height - text.Height - 6, text.Width + 12, text.Height + 6));
            dc.DrawText(text, new Point(width - text.Width - 6, height - text.Height - 3));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    public static void SavePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>保存のダイアログを出して保存する。既定の場所は ピクチャ\RigSight。取り消したら false。</summary>
    /// <param name="baseName">ファイル名の頭(例: 「履歴」)。日時を足して .png にする。</param>
    public static bool SaveWithDialog(FrameworkElement element, AppServices services, string baseName, Window? owner = null)
    {
        var now = services.Clock.UtcNow;
        var bitmap = Render(element, now);
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "RigSight");
        var fileName = $"RigSight_{baseName}_{now.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.png";
        while (true)
        {
            var dialog = new SaveFileDialog
            {
                Title = "画像で保存",
                Filter = "PNG 画像 (*.png)|*.png",
                FileName = fileName,
                DefaultExt = ".png",
                AddExtension = true,
                OverwritePrompt = true,
            };
            if (Directory.Exists(folder))
            {
                dialog.InitialDirectory = folder;
            }
            else
            {
                dialog.DefaultDirectory = folder;
            }
            if (dialog.ShowDialog(owner) != true)
            {
                return false;
            }
            try
            {
                var dir = Path.GetDirectoryName(dialog.FileName);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                SavePng(bitmap, dialog.FileName);
                services.Log.Information("画像を保存しました: {Name}", Path.GetFileName(dialog.FileName));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
            {
                services.Log.Warning(ex, "画像を保存できませんでした");
                var reason = ex.Message;
                var i = reason.IndexOfAny(['\r', '\n']);
                Dialogs.Message(owner, $"保存できませんでした({(i < 0 ? reason : reason[..i])})");
                fileName = Path.GetFileName(dialog.FileName);
            }
        }
    }
}
