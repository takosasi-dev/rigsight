// 同じ LAN から今の値を読むだけの、小さな HTTP/1.1 のサーバー(TcpListener)。経路は GET /合言葉/ と GET /合言葉/api/now の 2 つだけ。
// 要求は敵が書いた物として扱う: ヘッダーは 8 KB まで・1 接続 5 秒・同時 8 本まで・本文は読まない・毎回閉じる。1 接続の失敗でサーバーを落とさない。
// 答えるのは、TCP の接続の一覧でこのポートの相手が全部ループバックか LAN の中の時だけ。待ち受けの失敗は理由の 1 行を持つ。
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using RigSight.Core.Remote;
using Serilog;

namespace RigSight.App.Net;

public sealed class LanServer : IDisposable
{
    public const int DefaultMaxHeaderBytes = 8 * 1024;
    public const int DefaultMaxConnections = 8;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    public const string HtmlPolicy = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; form-action 'none'";

    private static readonly byte[] HeadEnd = "\r\n\r\n"u8.ToArray();
    private static readonly byte[] Html = Encoding.UTF8.GetBytes(LanPage.Html);

    private readonly IPAddress _address;
    private readonly int _port;
    private readonly string _token;
    private readonly Func<string> _json;
    private readonly ILogger _log;
    private readonly TimeSpan _timeout;
    private readonly int _maxHeaderBytes;
    private readonly int _maxConnections;
    private readonly Func<int, IReadOnlyList<IPAddress>> _peers;
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _stopToken;
    private TcpListener? _listener;
    private int _active;
    private bool _disposed;

    /// <param name="address">待ち受けるアドレス(本番は全部のアドレス、試験はループバック)。</param>
    /// <param name="port">0 なら空いているポート(試験)。</param>
    /// <param name="json">今の値の JSON を作る(接続のスレッドで呼ぶ)。</param>
    /// <param name="timeout">試験用。null なら 5 秒。</param>
    /// <param name="peers">試験用。待ち受けのポートにつないでいる相手のアドレスの一覧。null なら ConnectedPeers。</param>
    public LanServer(IPAddress address, int port, string token, Func<string> json, ILogger log,
        TimeSpan? timeout = null, int maxHeaderBytes = DefaultMaxHeaderBytes, int maxConnections = DefaultMaxConnections,
        Func<int, IReadOnlyList<IPAddress>>? peers = null)
    {
        _peers = peers ?? ConnectedPeers;
        _address = address;
        _port = port;
        _token = token;
        _json = json;
        _log = log;
        _timeout = timeout ?? DefaultTimeout;
        _maxHeaderBytes = maxHeaderBytes;
        _maxConnections = maxConnections;
        _stopToken = _stop.Token;
    }

    /// <summary>待ち受けているポート(始める前・失敗したら 0)。</summary>
    public int Port { get; private set; }

    /// <summary>始められなかった理由の 1 行(始まっていれば null)。</summary>
    public string? Error { get; private set; }

    /// <summary>今つないでいる接続の数(試験用)。</summary>
    internal int ActiveConnections => Volatile.Read(ref _active);

    /// <summary>待ち受けを始める。合言葉の形が違う・ポートが使用中などは false で、理由を Error に入れる(例外は出さない)。</summary>
    public bool Start()
    {
        if (_disposed || _listener is not null)
        {
            return _listener is not null;
        }
        if (!RemoteToken.IsWellFormed(_token))
        {
            Error = "合言葉がありません";
            return false;
        }
        var listener = new TcpListener(_address, _port) { ExclusiveAddressUse = true };
        try
        {
            listener.Start(_maxConnections);
        }
        catch (SocketException ex)
        {
            listener.Stop();
            Error = ex.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse => $"ポート {_port} は、ほかのソフトが使っています",
                SocketError.AccessDenied => $"ポート {_port} を使う許可がありません",
                _ => "待ち受けを始められませんでした(" + FirstLine(ex.Message) + ")",
            };
            _log.Warning("LAN の待ち受けを始められませんでした({Code})", ex.SocketErrorCode);
            return false;
        }
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Error = null;
        _log.Information("LAN の待ち受けを始めました(ポート {Port})", Port);
        _ = Task.Run(AcceptLoopAsync);
        return true;
    }

    private async Task AcceptLoopAsync()
    {
        var stop = _stopToken;
        while (!stop.IsCancellationRequested && _listener is { } listener)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                // 受け付けの一時的な失敗(相手が先に切ったなど)。続ける。回り続けないよう少し待つ
                _log.Debug("LAN の受け付けに失敗しました({Code})", ex.SocketErrorCode);
                await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
                continue;
            }
            if (Interlocked.Increment(ref _active) > _maxConnections)
            {
                // 同時の接続の上限を超えた分は、何も返さずに閉じる
                Interlocked.Decrement(ref _active);
                client.Dispose();
                continue;
            }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                // TcpClient からは相手のアドレスを読めないので、接続の一覧で確かめる。LAN の外の相手が 1 つでもいれば、誰にも答えずに閉じる
                if (!RemotePeer.AllAllowed(_peers(Port)))
                {
                    return;
                }
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stopToken);
                // 読みと書きの全体の締め切り(1 バイトずつ送り続ける相手もここで切る)
                deadline.CancelAfter(_timeout);
                var stream = client.GetStream();
                var (status, body, type) = await ReadAndRouteAsync(stream, deadline.Token).ConfigureAwait(false);
                if (status != 0)
                {
                    await WriteAsync(stream, status, body, type, deadline.Token).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            // 途中で切れた・時間切れ・値の写しを作れなかった。1 接続の失敗は記録だけ(相手が applog を膨らませないよう Debug)
            _log.Debug("LAN の接続を閉じました({Kind})", ex.GetType().Name);
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    /// <summary>ヘッダーの終わりまで読み、応答の中身を決める。何も返さずに閉じるときは status 0。</summary>
    private async Task<(int Status, byte[] Body, string? Type)> ReadAndRouteAsync(NetworkStream stream, CancellationToken cancel)
    {
        var buffer = new byte[_maxHeaderBytes];
        var length = 0;
        int end;
        while ((end = buffer.AsSpan(0, length).IndexOf(HeadEnd)) < 0)
        {
            if (length == buffer.Length)
            {
                return (431, [], null);
            }
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancel).ConfigureAwait(false);
            if (read == 0)
            {
                return (0, [], null); // 要求の途中で切れた
            }
            length += read;
        }
        var lineEnd = buffer.AsSpan(0, end).IndexOf("\r\n"u8);
        var line = Encoding.Latin1.GetString(buffer, 0, lineEnd < 0 ? end : lineEnd);
        return RemoteRequest.Parse(line, _token) switch
        {
            RemoteRoute.Page => (200, Html, "text/html; charset=utf-8"),
            RemoteRoute.Api => (200, Encoding.UTF8.GetBytes(_json()), "application/json; charset=utf-8"),
            RemoteRoute.MethodNotAllowed => (405, [], null),
            RemoteRoute.BadRequest => (400, [], null),
            _ => (404, [], null),
        };
    }

    private static async Task WriteAsync(NetworkStream stream, int status, byte[] body, string? type, CancellationToken cancel)
    {
        var head = new StringBuilder()
            .Append("HTTP/1.1 ").Append(status).Append(' ').Append(Reason(status)).Append("\r\n");
        if (type is not null)
        {
            head.Append("Content-Type: ").Append(type).Append("\r\n");
        }
        if (status == 405)
        {
            head.Append("Allow: GET\r\n");
        }
        head.Append("Content-Length: ").Append(body.Length).Append("\r\n")
            .Append("Cache-Control: no-store\r\n")
            .Append("X-Content-Type-Options: nosniff\r\n")
            .Append("Referrer-Policy: no-referrer\r\n");
        if (type?.StartsWith("text/html", StringComparison.Ordinal) == true)
        {
            head.Append("Content-Security-Policy: ").Append(HtmlPolicy).Append("\r\n");
        }
        head.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), cancel).ConfigureAwait(false);
        if (body.Length > 0)
        {
            await stream.WriteAsync(body, cancel).ConfigureAwait(false);
        }
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK",
        400 => "Bad Request",
        404 => "Not Found",
        405 => "Method Not Allowed",
        _ => "Request Header Fields Too Large",
    };

    /// <summary>
    /// このポートで受けた接続のうち、まだ送れる状態(つながっている・相手が送り終えた)の物の相手のアドレス。
    /// 閉じた後の行(TIME_WAIT など)は数えない。読めなければ空(誰にも答えない)。
    /// </summary>
    internal static IReadOnlyList<IPAddress> ConnectedPeers(int port)
    {
        try
        {
            return [.. IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections()
                .Where(c => c.LocalEndPoint.Port == port && c.State is TcpState.Established or TcpState.CloseWait)
                .Select(c => c.RemoteEndPoint.Address)];
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _stop.Cancel();
        if (_listener is { } listener)
        {
            listener.Stop();
            _log.Information("LAN の待ち受けを止めました");
        }
        _listener = null;
        _stop.Dispose();
    }

    private static string FirstLine(string text)
    {
        var i = text.IndexOfAny(['\r', '\n']);
        return i < 0 ? text : text[..i];
    }
}
