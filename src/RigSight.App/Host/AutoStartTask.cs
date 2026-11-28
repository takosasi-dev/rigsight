// ログオン時の自動起動のタスク(仕様書 9.10・FR-39・E-25)を schtasks.exe で作る・消す・確かめる。
// XML は一時ファイル(UTF-16)に書き、使い終わったら必ず消す。XML を作る所と Query の出力を読む所は schtasks を呼ばない純粋な関数。
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Serilog;

namespace RigSight.App.Host;

public sealed class AutoStartTask(ILogger log) : RigSight.App.Pages.Settings.IAutoStart
{
    public const string TaskName = @"\RigSight\AutoStart";
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private readonly ILogger _log = log;

    /// <summary>タスクが実在するか(最後の Refresh の時点)。</summary>
    public bool Exists { get; private set; }

    /// <summary>タスクに登録されている exe のパス。無ければ null。</summary>
    public string? RegisteredPath { get; private set; }

    /// <summary>登録されている exe が今の exe と同じか(E-25。違えば設定の画面に「パスが違います」)。</summary>
    public bool PathMatches => RegisteredPath is { } p && CurrentExe is { } c && SamePath(p, c);

    private static string? CurrentExe => Environment.ProcessPath;

    /// <summary>タスクを今の exe で作る(あれば上書き)。成功は null、失敗は標準エラーの1行目。</summary>
    public string? Enable()
    {
        if (CurrentExe is not { } exe || WindowsIdentity.GetCurrent().User?.Value is not { } sid)
        {
            return "実行中の exe のパスか、ユーザーを読めませんでした";
        }
        var temp = Path.Combine(Path.GetTempPath(), $"RigSight-AutoStart-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(temp, BuildXml(exe, sid), Encoding.Unicode);
            var (code, _, error) = Run("/Create", "/XML", temp, "/TN", TaskName, "/F");
            if (code != 0)
            {
                _log.Warning("自動起動のタスクを作れませんでした(終了コード {Code}): {Error}", code, error);
                return FirstLine(error, code);
            }
            _log.Information("自動起動のタスクを作りました");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            _log.Error(ex, "自動起動のタスクを作れませんでした");
            return FirstLine(ex.Message, -1);
        }
        finally
        {
            DeleteTemp(temp);
            Refresh();
        }
    }

    /// <summary>タスクを消す。成功は null、失敗は標準エラーの1行目。</summary>
    public string? Disable()
    {
        try
        {
            var (code, _, error) = Run("/Delete", "/TN", TaskName, "/F");
            if (code != 0)
            {
                _log.Warning("自動起動のタスクを消せませんでした(終了コード {Code}): {Error}", code, error);
                return FirstLine(error, code);
            }
            _log.Information("自動起動のタスクを消しました");
            return null;
        }
        catch (Win32Exception ex)
        {
            _log.Error(ex, "自動起動のタスクを消せませんでした");
            return FirstLine(ex.Message, -1);
        }
        finally
        {
            Refresh();
        }
    }

    /// <summary>タスクの有無と登録されている exe のパスを読み直す。</summary>
    public void Refresh()
    {
        try
        {
            var (code, output, _) = Run("/Query", "/TN", TaskName, "/XML");
            Exists = code == 0;
            RegisteredPath = Exists ? ReadTaskFile() ?? ReadCommand(output) : null;
        }
        catch (Win32Exception ex)
        {
            _log.Error(ex, "自動起動のタスクを確かめられませんでした");
            Exists = false;
            RegisteredPath = null;
        }
    }

    /// <summary>
    /// タスクの定義のファイル(UTF-16)から exe のパスを読む。schtasks の出力はコンソールのコードページなので、
    /// 日本語の入ったパスが化けて「パスが違います」になるのを避ける。読めなければ null(呼び側が出力から読む)。
    /// </summary>
    private string? ReadTaskFile()
    {
        var file = Path.Combine(Environment.SystemDirectory, "Tasks", "RigSight", "AutoStart");
        try
        {
            return File.Exists(file) ? ReadCommand(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "自動起動のタスクの定義を読めませんでした");
            return null;
        }
    }

    private void DeleteTemp(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "自動起動のタスクの一時ファイルを消せませんでした");
        }
    }

    /// <summary>schtasks.exe を System32 から起動する(昇格したプロセスなので、PATH の別の物を拾わない)。</summary>
    private static (int Code, string Output, string Error) Run(params string[] args)
    {
        // schtasks はコンソールのコードページ(日本語の Windows では OEM の 932)で書く
        var encoding = ConsoleEncoding();
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }
        using var process = Process.Start(info) ?? throw new Win32Exception("schtasks.exe を起動できませんでした");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error.GetAwaiter().GetResult());
    }

    private static Encoding ConsoleEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var codePage = CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
        return Encoding.GetEncoding(codePage);
    }

    /// <summary>9.10 の表のタスクの XML(UTF-16 の宣言つき)。userId は SID か「ドメイン\名前」。</summary>
    internal static string BuildXml(string exePath, string userId)
    {
        var doc = new XDocument(
            new XDeclaration("1.0", "UTF-16", null),
            new XElement(Ns + "Task", new XAttribute("version", "1.2"),
                new XElement(Ns + "RegistrationInfo",
                    new XElement(Ns + "Description", "RigSight をログオン時にトレイで起動します")),
                new XElement(Ns + "Triggers",
                    new XElement(Ns + "LogonTrigger",
                        new XElement(Ns + "Enabled", "true"),
                        new XElement(Ns + "UserId", userId))),
                new XElement(Ns + "Principals",
                    new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                        new XElement(Ns + "UserId", userId),
                        new XElement(Ns + "LogonType", "InteractiveToken"),
                        new XElement(Ns + "RunLevel", "HighestAvailable"))),
                new XElement(Ns + "Settings",
                    new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                    new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                    // 既定の 7 は通常より低い優先度で、負荷の高い時(値がいちばん要る時)に取得が遅れる。4 は通常の優先度
                    new XElement(Ns + "Priority", "4")),
                new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                    new XElement(Ns + "Exec",
                        new XElement(Ns + "Command", "\"" + exePath + "\""),
                        new XElement(Ns + "Arguments", "--tray")))));
        return doc.Declaration + "\r\n" + doc.ToString();
    }

    /// <summary>/Query /XML の出力から、最初の Exec の Command(前後の引用符と空白を外す)を読む。読めなければ null。</summary>
    internal static string? ReadCommand(string queryXml)
    {
        try
        {
            var doc = XDocument.Parse(queryXml.Trim());
            var command = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Command")?.Value;
            var path = command?.Trim().Trim('"').Trim();
            return string.IsNullOrEmpty(path) ? null : path;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>パスが同じか(大文字小文字を区別しない。環境変数を展開し、完全なパスにしてから比べる)。</summary>
    internal static bool SamePath(string registered, string current)
    {
        try
        {
            return string.Equals(Path.GetFullPath(Environment.ExpandEnvironmentVariables(registered)), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string FirstLine(string text, int code)
    {
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return line ?? string.Create(CultureInfo.InvariantCulture, $"schtasks.exe の終了コード {code}");
    }
}
