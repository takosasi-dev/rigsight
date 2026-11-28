// 新しい版の確認の本物の取得元: GitHub の Releases の一覧を1回 GET するだけ(このソフトの通信はこれ1つ)。
// 送るのは User-Agent(RigSight/版)と Accept だけ。クッキーなし・時間切れ 10 秒・やり直しなし・応答は 1 MB まで。
// 何もダウンロードしない・実行しない。試験は作り物の HttpMessageHandler を差し込む(本物の通信をしない)。
using System.Net.Http;
using System.Net.Http.Headers;
using RigSight.Core.Update;

namespace RigSight.App.Net;

#pragma warning disable RS0030 // 通信してよいのはこのフォルダだけ
public sealed class GitHubReleaseFeed : IReleaseFeed, IDisposable
{
    public const string Url = "https://api.github.com/repos/takosasi-dev/rigsight/releases?per_page=10";
    public const string AcceptType = "application/vnd.github+json";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient _http;
    private readonly ProductInfoHeaderValue _userAgent;

    /// <param name="version">今の版(User-Agent に入れる。3つの数にそろえる)。</param>
    /// <param name="handler">試験用の作り物。null なら本物(クッキーなし)。</param>
    /// <param name="timeout">試験用。null なら 10 秒。</param>
    public GitHubReleaseFeed(Version version, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        _userAgent = new ProductInfoHeaderValue("RigSight", ReleaseCheck.Normalize(version).ToString(3));
        _http = new HttpClient(handler ?? new SocketsHttpHandler { UseCookies = false }, disposeHandler: true)
        {
            Timeout = timeout ?? DefaultTimeout,
            MaxResponseContentBufferSize = ReleaseCheck.MaxBytes,
        };
    }

    public async Task<string> FetchReleasesJsonAsync(CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.UserAgent.Add(_userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(AcceptType));
        // 既定の ResponseContentRead で本文まで読む: 時間切れが本文の読み取りまで効き、上限を超えたら例外になる
        using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        // 応答の charset は信用せず UTF-8 で読む(知らない charset の名前で別の型の例外を出さない)
        var bytes = await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    public void Dispose() => _http.Dispose();
}
#pragma warning restore RS0030
