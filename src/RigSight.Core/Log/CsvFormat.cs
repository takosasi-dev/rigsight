// CSV のログの書式(仕様書 9.3・9.6): 種類ごとの単位と桁、時刻の形、ファイル名の形、見出しの引用。
// 統合のときに Format.ValueFormat と1つにまとめる前提で、ログ用の表をここに持つ。
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RigSight.Core.Model;

namespace RigSight.Core.Log;

internal static partial class CsvFormat
{
    public const string UtcFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    public const string LocalFormat = "yyyy/MM/dd HH:mm:ss";
    public const string NameStampFormat = "yyyyMMdd-HHmmss";
    public const string Prefix = "rigsight_";

    /// <summary>CSV の単位。Throughput は換算前の B/s、TimeSpan は秒。単位の無い種類は空。</summary>
    public static string Unit(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => "°C",
        SensorKind.Load => "%",
        SensorKind.Clock => "MHz",
        SensorKind.Voltage => "V",
        SensorKind.Current => "A",
        SensorKind.Power => "W",
        SensorKind.Fan => "RPM",
        SensorKind.Control => "%",
        SensorKind.Level => "%",
        SensorKind.Data => "GB",
        SensorKind.SmallData => "MB",
        SensorKind.Throughput => "B/s",
        SensorKind.Frequency => "Hz",
        SensorKind.TimeSpan => "s",
        SensorKind.FrameRate => "fps",
        SensorKind.FrameTime => "ms",
        _ => "",
    };

    /// <summary>小数の桁。TimeSpan は丸めない(-1)。</summary>
    public static int Digits(SensorKind kind) => kind switch
    {
        SensorKind.Clock or SensorKind.Fan or SensorKind.Control or SensorKind.SmallData or SensorKind.Frequency => 0,
        SensorKind.Current or SensorKind.Data => 2,
        SensorKind.Voltage or SensorKind.Factor => 3,
        SensorKind.TimeSpan => -1,
        _ => 1,
    };

    public static void AppendValue(StringBuilder sb, SensorKind kind, double? value)
    {
        if (value is not { } v || !double.IsFinite(v))
        {
            return; // 値なしは空欄(INV-6)
        }
        var digits = Digits(kind);
        if (digits < 0)
        {
            sb.Append(v.ToString("R", CultureInfo.InvariantCulture));
            return;
        }
        var r = Math.Round(v, digits, MidpointRounding.AwayFromZero);
        if (r == 0)
        {
            r = 0; // -0 を「-0.0」と書かない
        }
        sb.Append(r.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
    }

    public static string Header(string displayName, string unit) => unit.Length == 0 ? displayName : $"{displayName} [{unit}]";

    /// <summary>同じ見出しの2つ目から「 (2)」「 (3)」を付ける。</summary>
    public static List<string> Dedupe(IEnumerable<string> headers)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var h in headers)
        {
            var n = seen.GetValueOrDefault(h) + 1;
            seen[h] = n;
            result.Add(n == 1 ? h : $"{h} ({n})");
        }
        return result;
    }

    /// <summary>RFC 4180: カンマ・ダブルクォート・改行を含むときだけ引用する。</summary>
    public static string Quote(string field) =>
        field.AsSpan().IndexOfAny(",\"\r\n") < 0 ? field : "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    public static string FileStem(DateTime local) => Prefix + local.ToString(NameStampFormat, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^rigsight_(\d{8}-\d{6})\.(csv|meta\.json)$", RegexOptions.CultureInvariant)]
    private static partial Regex LogFileName();

    /// <summary>ファイル名が 9.6 の形なら、名前の時刻(ローカル)を UTC にして返す。</summary>
    public static bool TryParseName(string fileName, out DateTime startUtc, out bool isCsv)
    {
        startUtc = default;
        isCsv = false;
        var m = LogFileName().Match(fileName);
        if (!m.Success || !DateTime.TryParseExact(m.Groups[1].Value, NameStampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out var local))
        {
            return false;
        }
        startUtc = local.ToUniversalTime();
        isCsv = m.Groups[2].Value == "csv";
        return true;
    }

    public static string MetaPathFor(string csvPath) =>
        Path.Combine(Path.GetDirectoryName(csvPath) ?? "", Path.GetFileNameWithoutExtension(csvPath) + ".meta.json");
}
