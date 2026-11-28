// 公開中の版の一覧の取得元の契約。本物は App の Net フォルダにあり、そこだけが通信する。
// 撮影と試験は作り物を渡す(通信しない)。
namespace RigSight.Core.Update;

public interface IReleaseFeed
{
    /// <summary>GitHub の Releases の一覧(JSON の配列)をそのまま返す。失敗は例外で知らせる
    /// (HttpRequestException・TaskCanceledException・IOException のどれか)。</summary>
    Task<string> FetchReleasesJsonAsync(CancellationToken cancel);
}
