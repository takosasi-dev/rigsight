// 同じ LAN から見る画面の守り: 合言葉(作る・形の確かめ・時間が一定の比較)、要求の 1 行目の解析、相手のアドレスの確かめ。
// 受け取る要求は全部敵が書いた物として扱う。GET の決まった 2 つの経路だけを通し、ほかは同じ答え(404)にする。
// 通信はしない(純粋)。待ち受けは App の Net の中にある。
using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace RigSight.Core.Remote;

/// <summary>要求の行き先。</summary>
public enum RemoteRoute { Page, Api, NotFound, MethodNotAllowed, BadRequest }

public static class RemoteToken
{
    /// <summary>乱数のバイト数(192 ビット)。URL に使える 32 文字になる。</summary>
    public const int Bytes = 24;
    public const int Length = 32;

    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(Bytes));

    /// <summary>32 文字の英数字・「-」「_」だけか。</summary>
    public static bool IsWellFormed(string? token) =>
        token is { Length: Length } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>時間が一定の比較。形の違う合言葉とは何も一致しない。</summary>
    public static bool Matches(string candidate, string token) =>
        IsWellFormed(token)
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(candidate), Encoding.ASCII.GetBytes(token));
}

public static class RemoteRequest
{
    /// <summary>要求の 1 行目の長さの上限(合言葉の URL は 50 文字ほど)。</summary>
    public const int MaxLineLength = 1024;
    public const string ApiPath = "api/now";

    /// <summary>
    /// 要求の 1 行目(「GET /合言葉/ HTTP/1.1」)から行き先を決める。形が違えば BadRequest、GET でなければ MethodNotAllowed、
    /// 経路が違えば(合言葉の違い・「..」・%2e・クエリつきも)NotFound。パスは復号せず、生の文字のまま比べる。
    /// </summary>
    public static RemoteRoute Parse(string line, string token)
    {
        if (line.Length > MaxLineLength)
        {
            return RemoteRoute.BadRequest;
        }
        var parts = line.Split(' ');
        if (parts.Length != 3
            || parts[0] is not { Length: >= 1 and <= 16 } method || !method.All(char.IsAsciiLetterUpper)
            || parts[1] is not { Length: >= 1 } target || !target.All(c => c is >= '!' and <= '~')
            || parts[2] is not ("HTTP/1.1" or "HTTP/1.0"))
        {
            return RemoteRoute.BadRequest;
        }
        if (method != "GET")
        {
            return RemoteRoute.MethodNotAllowed;
        }
        // "/" + 合言葉 + 残り。残りは "/" か "/api/now" だけ
        if (target[0] != '/')
        {
            return RemoteRoute.NotFound;
        }
        var slash = target.IndexOf('/', 1);
        if (slash < 0)
        {
            return RemoteRoute.NotFound;
        }
        var rest = target[slash..];
        var route = rest switch
        {
            "/" => RemoteRoute.Page,
            "/" + ApiPath => RemoteRoute.Api,
            _ => RemoteRoute.NotFound,
        };
        return route != RemoteRoute.NotFound && RemoteToken.Matches(target[1..slash], token) ? route : RemoteRoute.NotFound;
    }
}

public static class RemotePeer
{
    /// <summary>
    /// 答えてよい相手か: ループバック・プライベート(10/8・172.16/12・192.168/16)・リンクローカル(169.254/16、fe80::/10)・
    /// IPv6 のユニークローカル(fc00::/7)。IPv4 を写した IPv6 は IPv4 に直して判定する。
    /// </summary>
    /// <summary>つないでいる相手が 1 つ以上あり、全部が答えてよい相手か(1 つでも外の相手がいれば false)。</summary>
    public static bool AllAllowed(IReadOnlyList<IPAddress> peers) => peers.Count > 0 && peers.All(IsAllowed);

    public static bool IsAllowed(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }
        var b = address.GetAddressBytes();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork =>
                b[0] == 10
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254),
            AddressFamily.InterNetworkV6 =>
                (b[0] == 0xfe && (b[1] & 0xc0) == 0x80)
                || (b[0] & 0xfe) == 0xfc,
            _ => false,
        };
    }
}
