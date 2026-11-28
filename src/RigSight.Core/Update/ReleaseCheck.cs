// 新しい版の確認の判定(通信はしない): GitHub の Releases の JSON から最大の版を選び、今の版と比べる。
// 受け取った JSON は信用しない。大きすぎる・壊れた・形の違う物は「分からない」にして、例外を外に出さない。
// 「今が自動の確認の時か」「トレイで知らせるか」の判定もここに置く(試験で時刻を固定するため)。
using System.Globalization;
using System.Text.Json;
using RigSight.Core.Settings;

namespace RigSight.Core.Update;

public enum UpdateStatus
{
    /// <summary>確認できなかった(通信の失敗・応答の形が違う・版が1つも読めない)。</summary>
    Unknown,
    UpToDate,
    NewerAvailable,
}

/// <summary>確認の結果。LatestTag は読めた最大の版のタグ(例 "v0.4.0")、ReleaseUrl は開いてよい https の URL。</summary>
public sealed record ReleaseCheckResult(UpdateStatus Status, string? LatestTag, string ReleaseUrl)
{
    public static ReleaseCheckResult Failed { get; } = new(UpdateStatus.Unknown, null, ReleaseCheck.ReleasesPage);
}

public static class ReleaseCheck
{
    public const string UrlPrefix = "https://github.com/takosasi-dev/rigsight/";
    public const string ReleasesPage = UrlPrefix + "releases";
    /// <summary>応答の大きさの上限(1 MB)。</summary>
    public const int MaxBytes = 1024 * 1024;
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    /// <summary>"v1.2.3" の形だけを版として読む(数は 0 以上の整数。前後の空白・4 桁目・後ろの文字は受けない)。</summary>
    public static bool TryParseTag(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (tag is null || tag.Length is < 6 or > 40 || tag[0] != 'v')
        {
            return false;
        }
        var parts = tag[1..].Split('.');
        if (parts.Length != 3)
        {
            return false;
        }
        var n = new int[3];
        for (var i = 0; i < 3; i++)
        {
            if (parts[i].Length == 0 || !parts[i].All(char.IsAsciiDigit)
                || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i]))
            {
                return false;
            }
        }
        version = new Version(n[0], n[1], n[2]);
        return true;
    }

    /// <summary>版を3つの数にそろえる(アセンブリの版は 4 桁なので、そのままだと 0.2.0 と 0.2.0.0 が違う物になる)。</summary>
    public static Version Normalize(Version v) => new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    /// <summary>JSON の配列を読み、draft でない物のうち最大の版を今の版と比べる。読めなければ Unknown。</summary>
    public static ReleaseCheckResult Evaluate(string? json, Version current)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxBytes)
        {
            return ReleaseCheckResult.Failed;
        }
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return ReleaseCheckResult.Failed;
            }
            Version? best = null;
            string? bestTag = null;
            string? bestUrl = null;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object
                    || !e.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False
                    || !e.TryGetProperty("tag_name", out var tagEl) || tagEl.ValueKind != JsonValueKind.String
                    || !TryParseTag(tagEl.GetString(), out var v))
                {
                    continue;
                }
                if (best is null || v > best)
                {
                    best = v;
                    bestTag = tagEl.GetString();
                    bestUrl = e.TryGetProperty("html_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                }
            }
            if (best is null)
            {
                return ReleaseCheckResult.Failed;
            }
            var url = SafeUrl(bestUrl);
            return best > Normalize(current)
                ? new ReleaseCheckResult(UpdateStatus.NewerAvailable, bestTag, url)
                : new ReleaseCheckResult(UpdateStatus.UpToDate, bestTag, url);
        }
        catch (JsonException)
        {
            return ReleaseCheckResult.Failed;
        }
    }

    /// <summary>決まった頭(https://github.com/takosasi-dev/rigsight/)で始まる URL だけを返す。違えば既定のリリースのページ。</summary>
    public static string SafeUrl(string? url) => IsSafeUrl(url) ? url! : ReleasesPage;

    private static readonly System.Buffers.SearchValues<char> UrlTailChars =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789./_-");

    public static bool IsSafeUrl(string? url)
    {
        // 頭の後ろは英数字と . / _ - だけ(コマンドの引数として渡すので、区切りに読まれる文字を通さない)
        if (url is null || url.Length > 300 || !url.StartsWith(UrlPrefix, StringComparison.Ordinal)
            || url.AsSpan(UrlPrefix.Length).ContainsAnyExcept(UrlTailChars)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }
        // 「../」で頭の外へ出る物を落とす(Uri が正規化した後の形でも頭が同じか)
        return uri.Scheme == Uri.UriSchemeHttps && uri.AbsoluteUri.StartsWith(UrlPrefix, StringComparison.Ordinal);
    }

    /// <summary>自動の確認の時か: 設定がオンで、前回が無いか、24 時間以上たったか、前回が未来(時計の巻き戻し)。</summary>
    public static bool IsDue(UpdateSettings settings, DateTime nowUtc) =>
        settings.CheckDaily
        && (settings.LastCheckedUtc is not { } last || last > nowUtc || nowUtc - last >= Interval);

    /// <summary>トレイで知らせるか: 新しい版があり、その版をまだ知らせていない。</summary>
    public static bool ShouldNotify(ReleaseCheckResult result, string? notifiedVersion) =>
        result is { Status: UpdateStatus.NewerAvailable, LatestTag: { } tag } && !string.Equals(tag, notifiedVersion, StringComparison.Ordinal);
}
