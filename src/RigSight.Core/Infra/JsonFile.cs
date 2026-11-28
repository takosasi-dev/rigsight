// JSON のファイルを「一時ファイルに書いて置き換える」で保存し、壊れていたら改名して空から始める共通の部品。
// 文字コードは UTF-8(BOM なし)、改行は LF。
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using RigSight.Core.Model;

namespace RigSight.Core.Infra;

/// <summary>読み込みの結果。BrokenRenamedTo は壊れたファイルを改名した先(無ければ null)。</summary>
public sealed record LoadResult<T>(T Value, string? BrokenRenamedTo, IReadOnlyList<string> Warnings);

public static class JsonFile
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            NewLine = "\n",
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }

    /// <summary>
    /// 読めない・形が壊れている・validate が false のとき、ファイルを「名前.broken-yyyyMMdd-HHmmss.json」に改名して fallback を返す。
    /// ファイルが無いときは改名せずに fallback を返す。
    /// </summary>
    public static LoadResult<T> Load<T>(string path, IClock clock, Func<T> fallback, Func<T, bool>? validate = null, JsonSerializerOptions? options = null)
    {
        if (!File.Exists(path))
        {
            return new LoadResult<T>(fallback(), null, []);
        }
        string reason;
        try
        {
            var text = File.ReadAllText(path, Encoding.UTF8);
            var value = JsonSerializer.Deserialize<T>(text, options ?? Options);
            if (value is not null && (validate is null || validate(value)))
            {
                return new LoadResult<T>(value, null, []);
            }
            reason = value is null ? "中身が空です" : "形が合いません";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            reason = ex.Message;
        }
        var renamed = RenameBroken(path, clock);
        return new LoadResult<T>(fallback(), renamed, [$"{Path.GetFileName(path)} を読めませんでした: {reason}"]);
    }

    public static string? RenameBroken(string path, IClock clock)
    {
        var stamp = clock.UtcNow.ToLocalTime().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var dir = Path.GetDirectoryName(path) ?? "";
        var target = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(path)}.broken-{stamp}.json");
        try
        {
            File.Move(path, target, overwrite: true);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>一時ファイルに書いてから置き換える。途中で失敗したら元のファイルは変わらず、一時ファイルは消す。</summary>
    public static void SaveAtomic<T>(string path, T value, JsonSerializerOptions? options = null, Action<string, string>? write = null)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        var temp = path + ".tmp";
        try
        {
            var text = JsonSerializer.Serialize(value, options ?? Options) + "\n";
            (write ?? WriteText)(temp, text);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static void WriteText(string path, string text) => File.WriteAllText(path, text, new UTF8Encoding(false));
}
