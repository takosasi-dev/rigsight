// 同じ LAN から見る画面の Core: 合言葉・要求の 1 行目の解析・相手のアドレス・今の値の写し(JSON)・設定の読み込みの検査。
// 要求は敵が書いた物として、壊れた形・巨大な行・パスの「..」と %2e・合言葉の 1 文字違い・GET 以外を全部通す。
using System.Net;
using System.Text.Json;
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Remote;
using RigSight.Core.Settings;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Remote;

public sealed class RemoteTokenTests
{
    private const string Token = "AbCdEfGhIjKlMnOpQrStUvWxYz012-_9";

    [Fact]
    public void Create_TwoTimes_AreWellFormedAndDifferent()
    {
        var a = RemoteToken.Create();
        var b = RemoteToken.Create();

        Assert.True(RemoteToken.IsWellFormed(a));
        Assert.True(RemoteToken.IsWellFormed(b));
        Assert.Equal(32, a.Length);
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData(Token, true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-_", false)]   // 31 文字
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-_9a", false)] // 33 文字
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-.9", false)]  // 「.」
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-/9", false)]  // 「/」
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-%9", false)]  // 「%」
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-あ9", false)]
    public void IsWellFormed_Table_MatchesTheShape(string? token, bool expected) =>
        Assert.Equal(expected, RemoteToken.IsWellFormed(token));

    [Theory]
    [InlineData(Token, true)]
    [InlineData("BbCdEfGhIjKlMnOpQrStUvWxYz012-_9", false)] // 先頭が 1 文字違い
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-_8", false)] // 末尾が 1 文字違い
    [InlineData("abCdEfGhIjKlMnOpQrStUvWxYz012-_9", false)] // 大文字小文字の違い
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-_", false)]  // 1 文字短い
    [InlineData("", false)]
    public void Matches_Candidate_OnlyTheExactToken(string candidate, bool expected) =>
        Assert.Equal(expected, RemoteToken.Matches(candidate, Token));

    [Fact]
    public void Matches_MalformedToken_NeverMatchesEvenItself()
    {
        Assert.False(RemoteToken.Matches("", ""));
        Assert.False(RemoteToken.Matches("short", "short"));
    }
}

public sealed class RemoteRequestTests
{
    private const string Token = "AbCdEfGhIjKlMnOpQrStUvWxYz012-_9";

    [Theory]
    [InlineData("GET /" + Token + "/ HTTP/1.1", RemoteRoute.Page)]
    [InlineData("GET /" + Token + "/ HTTP/1.0", RemoteRoute.Page)]
    [InlineData("GET /" + Token + "/api/now HTTP/1.1", RemoteRoute.Api)]
    // 合言葉の違い・無し・経路の違いは、どれも同じ 404
    [InlineData("GET /BbCdEfGhIjKlMnOpQrStUvWxYz012-_9/ HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /AbCdEfGhIjKlMnOpQrStUvWxYz012-_8/api/now HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET / HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET // HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET //api/now HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + " HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/api/now/ HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/api/NOW HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/index.html HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/?x=1 HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/api/now?x=1 HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/#a HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /favicon.ico HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET http://192.168.1.2/" + Token + "/ HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET * HTTP/1.1", RemoteRoute.NotFound)]
    // パスを下る・上る形は復号せずに比べるので 404
    [InlineData("GET /" + Token + "/../ HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/api/../api/now HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /../" + Token + "/ HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/%2e%2e/ HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/api%2fnow HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /%41bCdEfGhIjKlMnOpQrStUvWxYz012-_9/ HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "/./ HTTP/1.1", RemoteRoute.NotFound)]
    [InlineData("GET /" + Token + "\\ HTTP/1.1", RemoteRoute.NotFound)]
    // GET 以外
    [InlineData("POST /" + Token + "/api/now HTTP/1.1", RemoteRoute.MethodNotAllowed)]
    [InlineData("HEAD /" + Token + "/ HTTP/1.1", RemoteRoute.MethodNotAllowed)]
    [InlineData("PUT /" + Token + "/ HTTP/1.1", RemoteRoute.MethodNotAllowed)]
    [InlineData("DELETE /" + Token + "/ HTTP/1.1", RemoteRoute.MethodNotAllowed)]
    [InlineData("OPTIONS * HTTP/1.1", RemoteRoute.MethodNotAllowed)]
    // 形が違う
    [InlineData("", RemoteRoute.BadRequest)]
    [InlineData("GET", RemoteRoute.BadRequest)]
    [InlineData("GET /" + Token + "/", RemoteRoute.BadRequest)]
    [InlineData("get /" + Token + "/ HTTP/1.1", RemoteRoute.BadRequest)]
    [InlineData("GET  /" + Token + "/ HTTP/1.1", RemoteRoute.BadRequest)]
    [InlineData("GET /" + Token + "/ HTTP/1.1 ", RemoteRoute.BadRequest)]
    [InlineData("GET /" + Token + "/ HTTP/2.0", RemoteRoute.BadRequest)]
    [InlineData("GET /" + Token + "/ http/1.1", RemoteRoute.BadRequest)]
    [InlineData("GET\t/" + Token + "/ HTTP/1.1", RemoteRoute.BadRequest)]
    [InlineData("GET /" + Token + "/é HTTP/1.1", RemoteRoute.BadRequest)]
    [InlineData("GET /" + Token + "/\u0000 HTTP/1.1", RemoteRoute.BadRequest)]
    [InlineData("GETGETGETGETGETGE /" + Token + "/ HTTP/1.1", RemoteRoute.BadRequest)]
    [InlineData("\u0016\u0003\u0001 /x HTTP/1.1", RemoteRoute.BadRequest)]
    public void Parse_Table_RoutesOnlyTheTwoExactPaths(string line, RemoteRoute expected) =>
        Assert.Equal(expected, RemoteRequest.Parse(line, Token));

    [Theory]
    [InlineData(RemoteRequest.MaxLineLength, RemoteRoute.NotFound)]
    [InlineData(RemoteRequest.MaxLineLength + 1, RemoteRoute.BadRequest)]
    public void Parse_LongLine_RejectedOverTheLimit(int length, RemoteRoute expected)
    {
        const string head = "GET /";
        const string tail = " HTTP/1.1";
        var line = head + new string('a', length - head.Length - tail.Length) + tail;

        Assert.Equal(length, line.Length);
        Assert.Equal(expected, RemoteRequest.Parse(line, Token));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    public void Parse_MalformedToken_NothingMatches(string token)
    {
        Assert.Equal(RemoteRoute.NotFound, RemoteRequest.Parse("GET // HTTP/1.1", token));
        Assert.Equal(RemoteRoute.NotFound, RemoteRequest.Parse($"GET /{token}/ HTTP/1.1", token));
        Assert.Equal(RemoteRoute.NotFound, RemoteRequest.Parse($"GET /{token}/api/now HTTP/1.1", token));
    }
}

public sealed class RemotePeerTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.255.255.254", true)]
    [InlineData("::1", true)]
    [InlineData("10.0.0.0", true)]
    [InlineData("10.255.255.255", true)]
    [InlineData("9.255.255.255", false)]
    [InlineData("11.0.0.0", false)]
    [InlineData("172.15.255.255", false)]
    [InlineData("172.16.0.0", true)]
    [InlineData("172.31.255.255", true)]
    [InlineData("172.32.0.0", false)]
    [InlineData("192.167.255.255", false)]
    [InlineData("192.168.0.0", true)]
    [InlineData("192.168.255.255", true)]
    [InlineData("192.169.0.0", false)]
    [InlineData("169.253.255.255", false)]
    [InlineData("169.254.0.0", true)]
    [InlineData("169.254.255.255", true)]
    [InlineData("169.255.0.0", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("fe80::1", true)]
    [InlineData("febf:ffff::1", true)]
    [InlineData("fec0::1", false)]
    [InlineData("fe7f::1", false)]
    [InlineData("fc00::1", true)]
    [InlineData("fdff:ffff::1", true)]
    [InlineData("fbff::1", false)]
    [InlineData("fe00::1", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("::", false)]
    [InlineData("::ffff:192.168.1.5", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("::ffff:8.8.8.8", false)]
    [InlineData("::ffff:172.32.0.1", false)]
    public void IsAllowed_Table_LoopbackPrivateAndLinkLocalOnly(string address, bool expected) =>
        Assert.Equal(expected, RemotePeer.IsAllowed(IPAddress.Parse(address)));

    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "192.168.1.5" }, true)]
    [InlineData(new[] { "192.168.1.5", "127.0.0.1" }, true)]
    [InlineData(new[] { "192.168.1.5", "8.8.8.8" }, false)]
    [InlineData(new[] { "8.8.8.8" }, false)]
    public void AllAllowed_Peers_FalseWhenEmptyOrAnyOutside(string[] peers, bool expected) =>
        Assert.Equal(expected, RemotePeer.AllAllowed([.. peers.Select(IPAddress.Parse)]));
}

public sealed class RemoteSnapshotTests
{
    private static (SensorCatalog Catalog, SampleBatch Batch) Desktop(Action<FakeSensorSource>? add = null)
    {
        var s = FakeSensorSource.RealDesktop();
        add?.Invoke(s);
        var catalog = new SensorCatalog(s.Sensors, new Dictionary<string, string>(), new Dictionary<string, string>());
        return (catalog, s.Read(new DateTime(2026, 11, 29, 3, 4, 5, DateTimeKind.Utc)));
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static (double? Value, string Unit) V(JsonElement e) =>
        (e.GetProperty("value").ValueKind == JsonValueKind.Null ? null : e.GetProperty("value").GetDouble(), e.GetProperty("unit").GetString()!);

    [Fact]
    public void ToJson_Desktop_HasValuesUnitsAndModelNames()
    {
        var (catalog, batch) = Desktop();

        var root = Parse(RemoteSnapshot.ToJson(catalog, batch));

        Assert.Equal("2026-11-29T03:04:05Z", root.GetProperty("time").GetString());
        var cpu = root.GetProperty("cpu");
        Assert.Equal("Example CPU 8-Core", cpu.GetProperty("name").GetString());
        Assert.Equal((63.0, "°C"), V(cpu.GetProperty("temperature")));
        Assert.Equal((50.0, "%"), V(cpu.GetProperty("load")));
        Assert.Equal((65.0, "W"), V(cpu.GetProperty("power")));
        var gpu = root.GetProperty("gpu");
        Assert.Equal("Example GPU 8GB", gpu.GetProperty("name").GetString());
        Assert.Equal((46.0, "°C"), V(gpu.GetProperty("temperature")));
        Assert.Equal((75.8, "W"), V(gpu.GetProperty("power")));
        Assert.Equal((1456.0, "MB"), V(gpu.GetProperty("vramUsed")));
        Assert.Equal((8192.0, "MB"), V(gpu.GetProperty("vramTotal")));
        var memory = root.GetProperty("memory");
        Assert.Equal((24.19, "GB"), V(memory.GetProperty("used")));
        Assert.Equal((76.0, "%"), V(memory.GetProperty("load")));
        // FPS の計測が無い時は null
        Assert.Equal(JsonValueKind.Null, root.GetProperty("fps").ValueKind);
    }

    [Fact]
    public void ToJson_RoleWithoutSensor_ValueNullNotZero()
    {
        var (catalog, batch) = Desktop();

        var root = Parse(RemoteSnapshot.ToJson(catalog, batch));

        // Cpu.Clock は合成の値で、一覧に無い(取得の部品を通していない)
        Assert.Equal((null, ""), V(root.GetProperty("cpu").GetProperty("clock")));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ToJson_NonFiniteValue_IsNull(double bad)
    {
        var (catalog, batch) = Desktop();
        var key = catalog.Resolve(RoleIds.CpuTemperature)!.Value;
        var values = batch.Values.ToDictionary(p => p.Key, p => p.Value);
        values[key] = bad;

        var root = Parse(RemoteSnapshot.ToJson(catalog, batch with { Values = values }));

        Assert.Equal((null, "°C"), V(root.GetProperty("cpu").GetProperty("temperature")));
    }

    [Fact]
    public void ToJson_NoBatchYet_TimeAndValuesNull()
    {
        var (catalog, _) = Desktop();

        var root = Parse(RemoteSnapshot.ToJson(catalog, null));

        Assert.Equal(JsonValueKind.Null, root.GetProperty("time").ValueKind);
        Assert.Null(V(root.GetProperty("cpu").GetProperty("temperature")).Value);
        Assert.Null(V(root.GetProperty("memory").GetProperty("used")).Value);
    }

    [Fact]
    public void ToJson_DrivesAndFans_ListedWithNamesAndRoundedValues()
    {
        var (catalog, batch) = Desktop(s =>
        {
            const string hw = "/nvme/0";
            s.Add(DeviceKind.Storage, SensorKind.Temperature, "Temperature", hw + "/temperature/0", 38.26, "Example SSD 1TB", hw, "Storage");
            s.Add(DeviceKind.Storage, SensorKind.Load, "Used Space", hw + "/load/0", 41.54, "Example SSD 1TB", hw, "Storage");
            s.Add(DeviceKind.Storage, SensorKind.Level, "Remaining Life", hw + "/level/0", 97, "Example SSD 1TB", hw, "Storage");
            s.Add(DeviceKind.Motherboard, SensorKind.Fan, "Fan #1", "/lpc/nct0000/fan/1", 812.6, "Example Board", "/lpc/nct0000", "SuperIO");
            s.Add(DeviceKind.Motherboard, SensorKind.Fan, "Fan #2", "/lpc/nct0000/fan/2", 0, "Example Board", "/lpc/nct0000", "SuperIO");
        });

        var root = Parse(RemoteSnapshot.ToJson(catalog, batch));

        var drive = Assert.Single(root.GetProperty("drives").EnumerateArray());
        Assert.Equal("Example SSD 1TB", drive.GetProperty("name").GetString());
        Assert.Equal((38.3, "°C"), V(drive.GetProperty("temperature")));
        Assert.Equal((41.5, "%"), V(drive.GetProperty("usedSpace")));
        Assert.Equal((97.0, "%"), V(drive.GetProperty("life")));
        // 回っていない(0 RPM)ファンは出さない
        var fan = Assert.Single(root.GetProperty("fans").EnumerateArray());
        Assert.Equal("Fan #1", fan.GetProperty("name").GetString());
        Assert.Equal((813.0, "RPM"), V(fan.GetProperty("rpm")));
    }

    [Fact]
    public void ToJson_Fps_PresentWhenTheSyntheticSensorExists()
    {
        var (catalog, batch) = Desktop(s =>
        {
            s.Add(DeviceKind.Gpu, SensorKind.FrameRate, "FPS", "rigsight:" + RoleIds.FpsCurrent, 143.6, "Example GPU 8GB", "/gpu-nvidia/0", "GpuNvidia");
            s.Add(DeviceKind.Gpu, SensorKind.FrameTime, "Frame Time", "rigsight:" + RoleIds.FpsFrameTime, 6.96, "Example GPU 8GB", "/gpu-nvidia/0", "GpuNvidia");
        });

        var fps = Parse(RemoteSnapshot.ToJson(catalog, batch)).GetProperty("fps");

        Assert.Equal((144.0, "fps"), V(fps.GetProperty("current")));
        Assert.Equal((7.0, "ms"), V(fps.GetProperty("frameTime")));
        Assert.Null(V(fps.GetProperty("low1")).Value);
    }

    [Fact]
    public void ToJson_Text_HasNoSensorKeysOrPcIdentity()
    {
        var (catalog, batch) = Desktop();

        var json = RemoteSnapshot.ToJson(catalog, batch);

        Assert.DoesNotContain("/intelcpu", json, StringComparison.Ordinal);
        Assert.DoesNotContain("/gpu-nvidia", json, StringComparison.Ordinal);
        Assert.DoesNotContain("/ram", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Virtual Memory", json, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.MachineName, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.UserName, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ToJson_ModelNameWithMarkup_IsEscapedInJson()
    {
        var (catalog, batch) = Desktop(s =>
            s.Add(DeviceKind.Storage, SensorKind.Temperature, "Temperature", "/nvme/9/temperature/0", 30, "<img src=x onerror=alert(1)>", "/nvme/9", "Storage"));

        var json = RemoteSnapshot.ToJson(catalog, batch);

        Assert.DoesNotContain("<img", json, StringComparison.Ordinal);
        Assert.Equal("<img src=x onerror=alert(1)>", Parse(json).GetProperty("drives")[0].GetProperty("name").GetString());
    }
}

public sealed class RemoteSettingsTests
{
    [Fact]
    public void Defaults_OffPort28080NoToken()
    {
        var s = new RemoteSettings();

        Assert.False(s.Enabled);
        Assert.Equal(28080, s.Port);
        Assert.Null(s.Token);
    }

    [Theory]
    [InlineData(1023, 1024, true)]
    [InlineData(1024, 1024, false)]
    [InlineData(28080, 28080, false)]
    [InlineData(65535, 65535, false)]
    [InlineData(65536, 65535, true)]
    [InlineData(0, 1024, true)]
    [InlineData(-1, 1024, true)]
    public void Normalize_Port_ClampedToRange(int port, int expected, bool warned)
    {
        var s = new AppSettings { Remote = new RemoteSettings { Port = port } };

        var w = SettingsValidator.Normalize(s);

        Assert.Equal(expected, s.Remote.Port);
        Assert.Equal(warned, w.Any(x => x.StartsWith("remote.port", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-_9", "AbCdEfGhIjKlMnOpQrStUvWxYz012-_9")]
    [InlineData("", null)]
    [InlineData("short", null)]
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012-/9", null)]
    public void Normalize_Token_MalformedDropped(string token, string? expected)
    {
        var s = new AppSettings { Remote = new RemoteSettings { Enabled = true, Token = token } };

        SettingsValidator.Normalize(s);

        Assert.Equal(expected, s.Remote.Token);
        Assert.True(s.Remote.Enabled);
    }

    [Fact]
    public void Normalize_MissingSection_Defaults()
    {
        var s = new AppSettings { Remote = null! };

        SettingsValidator.Normalize(s);

        Assert.NotNull(s.Remote);
        Assert.False(s.Remote.Enabled);
    }
}
