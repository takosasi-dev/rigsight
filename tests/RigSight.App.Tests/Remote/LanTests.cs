// 同じ LAN から見る画面の App の試験: ループバックのポート 0 にだけ本物のサーバーを立て、TcpClient で要求を出して返った文字を調べる。
// 要求は敵が書いた物として、壊れた要求・8 KB を超えるヘッダー・何も送らずに居座る接続・少しずつ送る接続・同時に 9 本・
// 合言葉の 1 文字違い・「..」と %2e・POST と HEAD・LAN の外の相手を通す。LAN での待ち受けはしない。
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using RigSight.App.Net;
using RigSight.App.Pages.Settings;
using RigSight.App.Services;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using RigSight.Core.Remote;
using RigSight.Core.Settings;
using Serilog.Core;

namespace RigSight.App.Tests.Remote;

internal static class Http
{
    public const string Token = "AbCdEfGhIjKlMnOpQrStUvWxYz012-_9";
    public const string Json = """{"cpu":{"name":"Example CPU 8-Core"}}""";

    public static CancellationToken T => TestContext.Current.CancellationToken;

    public static LanServer Server(TimeSpan? timeout = null, Func<int, IReadOnlyList<IPAddress>>? peers = null, Func<string>? json = null)
    {
        var server = new LanServer(IPAddress.Loopback, 0, Token, json ?? (() => Json), Logger.None, timeout, peers: peers);
        Assert.True(server.Start(), server.Error);
        return server;
    }

    public static async Task<TcpClient> ConnectAsync(LanServer server)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, T);
        return client;
    }

    /// <summary>送って、閉じられるまで読む。途中で切られたら読めた分だけ返す。</summary>
    public static async Task<string> SendAsync(LanServer server, byte[] request)
    {
        using var client = await ConnectAsync(server);
        var stream = client.GetStream();
        try
        {
            await stream.WriteAsync(request, T);
        }
        catch (IOException)
        {
            // 先に閉じられた(応答は読めるだけ読む)
        }
        return await ReadAllAsync(stream);
    }

    public static Task<string> SendAsync(LanServer server, string request) => SendAsync(server, Encoding.Latin1.GetBytes(request));

    public static Task<string> GetAsync(LanServer server, string path) => SendAsync(server, $"GET {path} HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");

    public static async Task<string> ReadAllAsync(NetworkStream stream, int timeoutMs = 10000)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(T);
        cancel.CancelAfter(timeoutMs);
        var all = new MemoryStream();
        var buffer = new byte[4096];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, cancel.Token)) > 0)
            {
                all.Write(buffer, 0, read);
            }
        }
        catch (IOException)
        {
            // 相手が閉じた(RST)。読めた分を返す
        }
        return Encoding.UTF8.GetString(all.ToArray());
    }

    public static int Status(string response) =>
        response.Length >= 12 && response.StartsWith("HTTP/1.1 ", StringComparison.Ordinal) ? int.Parse(response[9..12], System.Globalization.CultureInfo.InvariantCulture) : 0;

    public static Dictionary<string, string> Headers(string response) =>
        response[..response.IndexOf("\r\n\r\n", StringComparison.Ordinal)].Split("\r\n").Skip(1)
            .Select(l => l.Split(": ", 2)).ToDictionary(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);

    public static string Body(string response) => response[(response.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..];

    public static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 10000)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < until, "時間内に条件がそろいませんでした");
            await Task.Delay(20, T);
        }
    }
}

public sealed class LanServerTests
{
    private static CancellationToken T => Http.T;

    [Fact]
    public void Defaults_AreTheLimitsOfTheContract()
    {
        Assert.Equal(8 * 1024, LanServer.DefaultMaxHeaderBytes);
        Assert.Equal(8, LanServer.DefaultMaxConnections);
        Assert.Equal(TimeSpan.FromSeconds(5), LanServer.DefaultTimeout);
    }

    [Fact]
    public async Task Get_Page_ReturnsHtmlWithSecurityHeaders()
    {
        using var server = Http.Server();

        var response = await Http.GetAsync(server, $"/{Http.Token}/");

        Assert.Equal(200, Http.Status(response));
        var h = Http.Headers(response);
        Assert.Equal("text/html; charset=utf-8", h["Content-Type"]);
        Assert.Equal("no-store", h["Cache-Control"]);
        Assert.Equal("nosniff", h["X-Content-Type-Options"]);
        Assert.Equal("no-referrer", h["Referrer-Policy"]);
        Assert.Equal("default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; form-action 'none'", h["Content-Security-Policy"]);
        Assert.Equal("close", h["Connection"]);
        var body = Http.Body(response);
        Assert.Equal(Encoding.UTF8.GetByteCount(body), int.Parse(h["Content-Length"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.StartsWith("<!doctype html>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_Page_HtmlIsSelfContainedAndHasNoSecrets()
    {
        using var server = Http.Server();

        var body = Http.Body(await Http.GetAsync(server, $"/{Http.Token}/"));

        // 外の資源を読まない・値は textContent で入れる・相対の api/now を取りに行く
        Assert.DoesNotContain("http://", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("src=", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<link", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("innerHTML", body, StringComparison.Ordinal);
        Assert.DoesNotContain("outerHTML", body, StringComparison.Ordinal);
        Assert.DoesNotContain("insertAdjacentHTML", body, StringComparison.Ordinal);
        Assert.DoesNotContain("document.write", body, StringComparison.Ordinal);
        Assert.Contains("textContent", body, StringComparison.Ordinal);
        Assert.Contains("fetch(\"api/now\"", body, StringComparison.Ordinal);
        Assert.Contains("接続が切れました", body, StringComparison.Ordinal);
        // 合言葉・PC の名前・利用者の名前を含まない
        Assert.DoesNotContain(Http.Token, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.MachineName, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.UserName, body, StringComparison.OrdinalIgnoreCase);
        // 絵文字を使わない(サロゲートペアの文字が無い)
        Assert.DoesNotContain(body, char.IsSurrogate);
    }

    [Fact]
    public async Task Get_Api_ReturnsJsonWithoutPagePolicy()
    {
        using var server = Http.Server();

        var response = await Http.GetAsync(server, $"/{Http.Token}/api/now");

        Assert.Equal(200, Http.Status(response));
        var h = Http.Headers(response);
        Assert.Equal("application/json; charset=utf-8", h["Content-Type"]);
        Assert.Equal("no-store", h["Cache-Control"]);
        Assert.Equal("nosniff", h["X-Content-Type-Options"]);
        Assert.Equal("no-referrer", h["Referrer-Policy"]);
        Assert.False(h.ContainsKey("Content-Security-Policy"));
        Assert.Equal(Http.Json, Http.Body(response));
    }

    [Theory]
    [InlineData("/BbCdEfGhIjKlMnOpQrStUvWxYz012-_9/")]       // 合言葉が 1 文字違い
    [InlineData("/AbCdEfGhIjKlMnOpQrStUvWxYz012-_8/api/now")]
    [InlineData("/")]
    [InlineData("/favicon.ico")]
    [InlineData("/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9/../")]
    [InlineData("/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9/%2e%2e/")]
    [InlineData("/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9/%2E%2E/api/now")]
    [InlineData("/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9/api/now?x=1")]
    [InlineData("/../../Windows/win.ini")]
    public async Task Get_OtherPath_SameEmpty404(string path)
    {
        using var server = Http.Server();

        var response = await Http.GetAsync(server, path);
        var unknown = await Http.GetAsync(server, "/nothing");

        Assert.Equal(404, Http.Status(response));
        Assert.Equal("", Http.Body(response));
        // 合言葉の当たり外れで応答を変えない
        Assert.Equal(unknown, response);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("HEAD")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task OtherMethod_405WithoutBody(string method)
    {
        using var server = Http.Server();

        var response = await Http.SendAsync(server, $"{method} /{Http.Token}/api/now HTTP/1.1\r\nHost: x\r\nContent-Length: 0\r\n\r\n");

        Assert.Equal(405, Http.Status(response));
        Assert.Equal("GET", Http.Headers(response)["Allow"]);
        Assert.Equal("", Http.Body(response));
    }

    [Theory]
    [InlineData("GARBAGE\r\n\r\n")]
    [InlineData("\r\n\r\n")]
    [InlineData("GET\r\n\r\n")]
    [InlineData("GET /x HTTP/9.9\r\n\r\n")]
    [InlineData("get /x HTTP/1.1\r\n\r\n")]
    public async Task BrokenRequest_400(string request)
    {
        using var server = Http.Server();

        var response = await Http.SendAsync(server, request);

        Assert.Equal(400, Http.Status(response));
    }

    [Fact]
    public async Task BinaryJunk_400AndServerStillAnswers()
    {
        using var server = Http.Server();
        var junk = new byte[600];
        new Random(7).NextBytes(junk);
        junk[^4] = (byte)'\r';
        junk[^3] = (byte)'\n';
        junk[^2] = (byte)'\r';
        junk[^1] = (byte)'\n';

        var response = await Http.SendAsync(server, junk);

        Assert.Contains(Http.Status(response), new[] { 0, 400 });
        Assert.Equal(200, Http.Status(await Http.GetAsync(server, $"/{Http.Token}/api/now")));
    }

    [Theory]
    [InlineData(LanServer.DefaultMaxHeaderBytes, true)]
    [InlineData(LanServer.DefaultMaxHeaderBytes + 1, false)]
    public async Task HeaderSize_AcceptedUpTo8KB(int total, bool accepted)
    {
        using var server = Http.Server();
        var head = $"GET /{Http.Token}/api/now HTTP/1.1\r\nX-Fill: ";
        const string end = "\r\n\r\n";
        var request = head + new string('a', total - head.Length - end.Length) + end;
        Assert.Equal(total, request.Length);

        var response = await Http.SendAsync(server, request);

        if (accepted)
        {
            Assert.Equal(200, Http.Status(response));
        }
        else
        {
            // 431 を返すか、返す前に切れる(どちらも中身は渡さない)
            Assert.Contains(Http.Status(response), new[] { 0, 431 });
            Assert.DoesNotContain(Http.Json, response, StringComparison.Ordinal);
        }
        Assert.Equal(200, Http.Status(await Http.GetAsync(server, $"/{Http.Token}/api/now")));
    }

    [Fact]
    public async Task HugeRequest_NeverAnswersWithContent()
    {
        using var server = Http.Server();

        var response = await Http.SendAsync(server, "GET /" + new string('a', 64 * 1024) + " HTTP/1.1\r\n\r\n");

        Assert.Contains(Http.Status(response), new[] { 0, 431 });
        Assert.Equal(200, Http.Status(await Http.GetAsync(server, $"/{Http.Token}/")));
    }

    [Fact]
    public async Task IdleConnection_ClosedAfterTimeoutAndOthersStillServed()
    {
        using var server = Http.Server(timeout: TimeSpan.FromMilliseconds(400));
        using var idle = await Http.ConnectAsync(server);

        // 居座る接続がある間も、ほかの要求には答える
        Assert.Equal(200, Http.Status(await Http.GetAsync(server, $"/{Http.Token}/api/now")));
        var started = Environment.TickCount64;
        var rest = await Http.ReadAllAsync(idle.GetStream());

        Assert.Equal("", rest);
        Assert.True(Environment.TickCount64 - started < 5000);
        await Http.WaitUntilAsync(() => server.ActiveConnections == 0);
    }

    [Fact]
    public async Task SlowDrip_CutAtTheDeadline()
    {
        using var server = Http.Server(timeout: TimeSpan.FromMilliseconds(500));
        using var client = await Http.ConnectAsync(server);
        var stream = client.GetStream();
        var request = Encoding.ASCII.GetBytes($"GET /{Http.Token}/api/now HTTP/1.1\r\nHost: x\r\n\r\n");

        var cut = false;
        try
        {
            // 1 バイトずつ 50 ms おきに送る(全部で 2 秒以上かかる)
            foreach (var b in request)
            {
                await stream.WriteAsync(new[] { b }, T);
                await Task.Delay(50, T);
            }
        }
        catch (IOException)
        {
            cut = true;
        }

        var rest = await Http.ReadAllAsync(stream);
        Assert.True(cut || rest.Length == 0, "締め切りを過ぎても答えました: " + rest);
        Assert.DoesNotContain(Http.Json, rest, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NinthConnection_ClosedWithoutAnswer()
    {
        using var server = Http.Server();
        var holders = new List<TcpClient>();
        try
        {
            for (var i = 0; i < 8; i++)
            {
                holders.Add(await Http.ConnectAsync(server));
            }
            await Http.WaitUntilAsync(() => server.ActiveConnections == 8);

            var ninth = await Http.GetAsync(server, $"/{Http.Token}/api/now");

            Assert.Equal("", ninth);
            Assert.Equal(8, server.ActiveConnections);
        }
        finally
        {
            foreach (var h in holders)
            {
                h.Dispose();
            }
        }
        // 居座りが閉じたら、また答える
        await Http.WaitUntilAsync(() => server.ActiveConnections == 0);
        Assert.Equal(200, Http.Status(await Http.GetAsync(server, $"/{Http.Token}/api/now")));
    }

    [Fact]
    public async Task ClientDisconnectsMidRequest_ServerSurvives()
    {
        using var server = Http.Server();
        for (var i = 0; i < 5; i++)
        {
            using var client = await Http.ConnectAsync(server);
            await client.GetStream().WriteAsync("GET /AbCd"u8.ToArray(), T);
        }

        await Http.WaitUntilAsync(() => server.ActiveConnections == 0);
        Assert.Equal(200, Http.Status(await Http.GetAsync(server, $"/{Http.Token}/")));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("127.0.0.1,203.0.113.9")]
    [InlineData("")]
    public async Task PeerOutsideLan_ClosedWithoutAnyByte(string peers)
    {
        using var server = Http.Server(peers: _ => [.. peers.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(IPAddress.Parse)]);

        var response = await Http.GetAsync(server, $"/{Http.Token}/api/now");

        Assert.Equal("", response);
    }

    [Fact]
    public async Task ConnectedPeers_LoopbackClient_IsListed()
    {
        using var server = Http.Server();
        using var client = await Http.ConnectAsync(server);

        await Http.WaitUntilAsync(() => LanServer.ConnectedPeers(server.Port).Count > 0);

        Assert.All(LanServer.ConnectedPeers(server.Port), a => Assert.True(IPAddress.IsLoopback(a)));
    }

    [Fact]
    public async Task JsonProviderThrows_ServerKeepsServing()
    {
        var fail = true;
        using var server = Http.Server(json: () => fail ? throw new InvalidOperationException("作り物の失敗") : Http.Json);

        var broken = await Http.GetAsync(server, $"/{Http.Token}/api/now");
        fail = false;

        Assert.DoesNotContain("200 OK", broken, StringComparison.Ordinal);
        await Http.WaitUntilAsync(() => server.ActiveConnections == 0);
        Assert.Equal(200, Http.Status(await Http.GetAsync(server, $"/{Http.Token}/api/now")));
    }

    [Fact]
    public void Start_PortInUse_FalseWithReason()
    {
        using var first = Http.Server();
        using var second = new LanServer(IPAddress.Loopback, first.Port, Http.Token, () => "{}", Logger.None);

        Assert.False(second.Start());
        Assert.Equal($"ポート {first.Port} は、ほかのソフトが使っています", second.Error);
        Assert.Equal(0, second.Port);
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    public void Start_MalformedToken_DoesNotListen(string token)
    {
        using var server = new LanServer(IPAddress.Loopback, 0, token, () => "{}", Logger.None);

        Assert.False(server.Start());
        Assert.Equal("合言葉がありません", server.Error);
        Assert.Equal(0, server.Port);
    }

    [Fact]
    public async Task Dispose_StopsListening()
    {
        var server = Http.Server();
        var port = server.Port;

        server.Dispose();

        using var client = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, port, T).AsTask());
    }
}

public sealed class LanServiceTests
{
    private sealed class Running : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class Rig
    {
        public RemoteSettings Settings { get; } = new();
        public List<(int Port, string Token, Running Running)> Starts { get; } = [];
        public string? FailWith;
        public bool SaveOk = true;
        public int Saves;

        public LanService Make() => new((port, token) =>
        {
            if (FailWith is { } e)
            {
                return (null, e);
            }
            var r = new Running();
            Starts.Add((port, token, r));
            return (r, null);
        }, () => [IPAddress.Parse("192.168.0.10"), IPAddress.Parse("10.0.0.5")], () => Settings, () =>
        {
            Saves++;
            return SaveOk;
        }, Logger.None);
    }

    [Fact]
    public void Apply_Off_DoesNotStart()
    {
        var rig = new Rig();
        using var lan = rig.Make();

        lan.Apply();

        Assert.Equal(LanState.Off, lan.State);
        Assert.Empty(rig.Starts);
        Assert.Empty(lan.Urls());
    }

    [Fact]
    public void SetEnabled_On_MakesTokenSavesAndStarts()
    {
        var rig = new Rig();
        using var lan = rig.Make();

        Assert.True(lan.SetEnabled(true));

        Assert.True(RemoteToken.IsWellFormed(rig.Settings.Token));
        var start = Assert.Single(rig.Starts);
        Assert.Equal((28080, rig.Settings.Token), (start.Port, start.Token));
        Assert.Equal(LanState.Listening, lan.State);
        Assert.Null(lan.Error);
        Assert.Equal([$"http://192.168.0.10:28080/{rig.Settings.Token}/", $"http://10.0.0.5:28080/{rig.Settings.Token}/"], lan.Urls());
    }

    [Fact]
    public void Apply_Twice_StartsOnce()
    {
        var rig = new Rig();
        rig.Settings.Enabled = true;
        using var lan = rig.Make();

        lan.Apply();
        lan.Apply();

        Assert.Single(rig.Starts);
    }

    [Fact]
    public void StartFails_FailedWithReason()
    {
        var rig = new Rig { FailWith = "ポート 28080 は、ほかのソフトが使っています" };
        using var lan = rig.Make();

        Assert.True(lan.SetEnabled(true));

        Assert.Equal(LanState.Failed, lan.State);
        Assert.Equal("ポート 28080 は、ほかのソフトが使っています", lan.Error);
    }

    [Fact]
    public void SetPort_WhileRunning_RestartsOnNewPort()
    {
        var rig = new Rig();
        using var lan = rig.Make();
        lan.SetEnabled(true);

        Assert.True(lan.SetPort(30000));

        Assert.Equal(2, rig.Starts.Count);
        Assert.True(rig.Starts[0].Running.Disposed);
        Assert.Equal(30000, rig.Starts[1].Port);
        Assert.StartsWith("http://192.168.0.10:30000/", lan.Urls()[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1023, 1024)]
    [InlineData(65536, 65535)]
    public void SetPort_OutOfRange_Clamped(int port, int expected)
    {
        var rig = new Rig();
        using var lan = rig.Make();

        lan.SetPort(port);

        Assert.Equal(expected, rig.Settings.Port);
    }

    [Fact]
    public void RegenerateToken_WhileRunning_NewTokenAndRestart()
    {
        var rig = new Rig();
        using var lan = rig.Make();
        lan.SetEnabled(true);
        var before = rig.Settings.Token;

        Assert.True(lan.RegenerateToken());

        Assert.NotEqual(before, rig.Settings.Token);
        Assert.True(RemoteToken.IsWellFormed(rig.Settings.Token));
        Assert.True(rig.Starts[0].Running.Disposed);
        Assert.Equal(rig.Settings.Token, rig.Starts[1].Token);
    }

    [Fact]
    public void SaveFails_RestoresAndDoesNotStart()
    {
        var rig = new Rig { SaveOk = false };
        using var lan = rig.Make();

        Assert.False(lan.SetEnabled(true));

        Assert.False(rig.Settings.Enabled);
        Assert.Empty(rig.Starts);
        Assert.Equal(LanState.Off, lan.State);
    }

    [Fact]
    public void SetEnabled_Off_StopsAndDisposeStopsToo()
    {
        var rig = new Rig();
        var lan = rig.Make();
        lan.SetEnabled(true);

        lan.SetEnabled(false);

        Assert.True(rig.Starts[0].Running.Disposed);
        Assert.Equal(LanState.Off, lan.State);
        lan.SetEnabled(true);
        lan.Dispose();
        Assert.True(rig.Starts[1].Running.Disposed);
    }

    [Fact]
    public void ReadLocalAddresses_ThisPc_OnlyIPv4InsideLanAndNotLoopback()
    {
        // 待ち受けはしない(この PC の口の一覧を読むだけ)
        var addresses = LanService.ReadLocalAddresses();

        Assert.All(addresses, a =>
        {
            Assert.Equal(AddressFamily.InterNetwork, a.AddressFamily);
            Assert.False(IPAddress.IsLoopback(a));
            Assert.True(RemotePeer.IsAllowed(a));
        });
        Assert.Equal(addresses.Count, addresses.Distinct().Count());
    }

    [Fact]
    public async Task ServerStart_Loopback_ServesAndStops()
    {
        var start = LanService.ServerStart(IPAddress.Loopback, () => Http.Json, Logger.None);

        var (running, error) = start(0, Http.Token);

        Assert.Null(error);
        var server = Assert.IsType<LanServer>(running);
        Assert.Equal(200, Http.Status(await Http.GetAsync(server, $"/{Http.Token}/api/now")));
        server.Dispose();
    }

    [Fact]
    public void ServerStart_PortInUse_ReturnsReason()
    {
        using var first = Http.Server();

        var (running, error) = LanService.ServerStart(IPAddress.Loopback, () => "{}", Logger.None)(first.Port, Http.Token);

        Assert.Null(running);
        Assert.Equal($"ポート {first.Port} は、ほかのソフトが使っています", error);
    }
}

public sealed class LanWiringTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rigsight-tests", Guid.NewGuid().ToString("N"));

    private sealed class Clock : IClock
    {
        public DateTime UtcNow => new(2026, 11, 29, 3, 0, 0, DateTimeKind.Utc);
    }

    private sealed class Source : ISensorSource
    {
        private static readonly SensorKey Temp = new("/intelcpu/0/temperature/10");
        public IReadOnlyList<SensorInfo> Sensors { get; } =
            [new SensorInfo(Temp, DeviceKind.Cpu, "Example CPU 8-Core", "/intelcpu/0", SensorKind.Temperature, "CPU Package", 10) { HardwareType = "Cpu" }];
        public IReadOnlyList<DeviceStatus> Open() => [new DeviceStatus(DeviceKind.Cpu, true, null)];
        public SampleBatch Read(DateTime utcNow) => new(utcNow, new Dictionary<SensorKey, double?> { [Temp] = 61.24 });
        public IReadOnlyList<DeviceStatus> Rescan() => Open();
        public void Dispose() { }
    }

    private sealed class Static : IStaticInfoSource
    {
        public StaticInfo Read() => StaticInfo.Empty;
        public PawnIoState ReadPawnIo() => new(true, null);
    }

    private AppServices Make(IPAddress? lan)
    {
        Directory.CreateDirectory(_root);
        var clock = new Clock();
        return new AppServices(new AppEnvironment(new AppPaths(_root), clock, Logger.None, new Source(), new Static(), null,
            () => new PowerSnapshot(PowerLine.Ac, false), () => clock.UtcNow, a => a(), LanAddress: lan));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 後片付けの失敗でテストを落とさない
        }
    }

    [Fact]
    public void NoAddress_NoLanFeature()
    {
        using var services = Make(null);

        Assert.Null(services.Lan);
    }

    [Fact]
    public void WithAddress_LanOffByDefaultAndJsonFromCatalog()
    {
        using var services = Make(IPAddress.Loopback);
        services.StartSynchronously();
        services.PumpOnce();

        Assert.NotNull(services.Lan);
        Assert.False(services.Settings.Remote.Enabled);
        Assert.Equal(LanState.Off, services.Lan!.State);
        var cpu = JsonDocument.Parse(services.RemoteJson()).RootElement.GetProperty("cpu");
        Assert.Equal("Example CPU 8-Core", cpu.GetProperty("name").GetString());
        Assert.Equal(61.2, cpu.GetProperty("temperature").GetProperty("value").GetDouble());
    }
}

public sealed class RemoteSettingsViewTests
{
    [Theory]
    [InlineData(LanState.Off, null, "止まっています")]
    [InlineData(LanState.Listening, null, "待ち受けています(ポート 28080)")]
    [InlineData(LanState.Failed, "ポート 28080 は、ほかのソフトが使っています", "始められませんでした: ポート 28080 は、ほかのソフトが使っています")]
    [InlineData(LanState.Failed, null, "始められませんでした: 理由が分かりません")]
    public void StatusText_EachState_FixedWords(LanState state, string? error, string expected) =>
        Assert.Equal(expected, RemoteSettingsView.StatusText(state, 28080, error).Text);

    private static bool Has(DependencyObject root, string automationId) =>
        System.Windows.Automation.AutomationProperties.GetAutomationId(root) == automationId
        || LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().Any(c => Has(c, automationId));

    private static IEnumerable<string> Texts(DependencyObject root) =>
        (root is System.Windows.Controls.TextBlock t ? [t.Text] : Array.Empty<string>())
            .Concat(LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(Texts));

    [Fact]
    public void View_Off_ShowsSwitchNotesPortAndNoUrls()
    {
        Sta.Run(() =>
        {
            var settings = new RemoteSettings();
            using var lan = new LanService((_, _) => (null, "使わない"), () => [IPAddress.Parse("192.168.0.10")], () => settings, () => true, Logger.None);

            var view = new RemoteSettingsView(lan);

            foreach (var id in new[] { "Settings.RemoteEnabled", "Settings.RemoteStatus", "Settings.RemoteNotes", "Settings.RemotePort", "Settings.RemoteUrls", "Settings.RemoteRegenerate" })
            {
                Assert.True(Has(view, id), id);
            }
            var texts = Texts(view).ToList();
            foreach (var note in RemoteSettingsView.Notes)
            {
                Assert.Contains(note, texts);
            }
            Assert.Contains("止まっています", texts);
            Assert.DoesNotContain(texts, t => t.StartsWith("http://", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void View_Listening_ShowsOneUrlPerAddress()
    {
        Sta.Run(() =>
        {
            var settings = new RemoteSettings { Enabled = true, Token = Http.Token };
            using var lan = new LanService((_, _) => (new MemoryStream(), null), () => [IPAddress.Parse("192.168.0.10"), IPAddress.Parse("10.0.0.5")],
                () => settings, () => true, Logger.None);
            lan.Apply();

            var texts = Texts(new RemoteSettingsView(lan)).ToList();

            Assert.Contains($"http://192.168.0.10:28080/{Http.Token}/", texts);
            Assert.Contains($"http://10.0.0.5:28080/{Http.Token}/", texts);
            Assert.Contains("待ち受けています(ポート 28080)", texts);
        });
    }
}
