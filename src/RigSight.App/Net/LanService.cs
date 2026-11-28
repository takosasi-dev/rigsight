// 同じ LAN から見る画面の進め役: 設定(オン・ポート・合言葉)に合わせて待ち受けを始める・止める・やり直す。状態と開く URL を画面に渡す。
// 待ち受けは渡された関数で始める(本番は LanServer。撮影は待ち受けずに結果だけ返す作り物)。どれも UI スレッドで呼ぶ。
// 合言葉は初めてオンにした時に作る。applog に合言葉と URL は書かない。
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using RigSight.Core.Remote;
using RigSight.Core.Settings;
using Serilog;

namespace RigSight.App.Net;

public enum LanState { Off, Listening, Failed }

/// <summary>待ち受けを始める。成功なら止めるための物、失敗なら理由の 1 行。</summary>
public delegate (IDisposable? Running, string? Error) LanStart(int port, string token);

public sealed class LanService : IDisposable
{
    private readonly LanStart _start;
    private readonly Func<IReadOnlyList<IPAddress>> _localAddresses;
    private readonly Func<RemoteSettings> _settings;
    private readonly Func<bool> _save;
    private readonly ILogger _log;
    private IDisposable? _running;
    private (int Port, string Token)? _runningWith;
    private bool _disposed;

    /// <param name="localAddresses">この PC の LAN のアドレス(URL に使う)。</param>
    /// <param name="settings">毎回読む(設定は読み直しで実体が替わる)。</param>
    /// <param name="save">設定の保存。失敗したら false。</param>
    public LanService(LanStart start, Func<IReadOnlyList<IPAddress>> localAddresses, Func<RemoteSettings> settings, Func<bool> save, ILogger log)
    {
        _start = start;
        _localAddresses = localAddresses;
        _settings = settings;
        _save = save;
        _log = log;
    }

    /// <summary>本物の待ち受け(LanServer)を始める関数。</summary>
    public static LanStart ServerStart(IPAddress address, Func<string> json, ILogger log) => (port, token) =>
    {
        var server = new LanServer(address, port, token, json, log);
        if (server.Start())
        {
            return (server, null);
        }
        var error = server.Error;
        server.Dispose();
        return (null, error);
    };

    public LanState State { get; private set; }

    /// <summary>始められなかった理由の 1 行(Failed の時だけ)。</summary>
    public string? Error { get; private set; }

    public RemoteSettings Settings => _settings();

    /// <summary>状態か設定が変わった(UI スレッド)。</summary>
    public event Action? Changed;

    /// <summary>開く URL(この PC の LAN のアドレスごとに 1 つ)。合言葉が無ければ空。</summary>
    public IReadOnlyList<string> Urls()
    {
        var s = _settings();
        if (!RemoteToken.IsWellFormed(s.Token))
        {
            return [];
        }
        return [.. _localAddresses().Select(a => $"http://{(a.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + a + "]" : a.ToString())}:{s.Port}/{s.Token}/")];
    }

    /// <summary>設定に合わせて始める・止める(起動の時と、設定を変えた後)。</summary>
    public void Apply()
    {
        if (_disposed)
        {
            return;
        }
        var s = _settings();
        if (!s.Enabled)
        {
            Stop();
            State = LanState.Off;
            Error = null;
            Changed?.Invoke();
            return;
        }
        if (!RemoteToken.IsWellFormed(s.Token))
        {
            s.Token = RemoteToken.Create();
            _save();
        }
        var wanted = (s.Port, s.Token!);
        if (_running is not null && _runningWith == wanted)
        {
            Changed?.Invoke();
            return;
        }
        Stop();
        var (running, error) = _start(wanted.Port, wanted.Item2);
        _running = running;
        _runningWith = running is null ? null : wanted;
        State = running is null ? LanState.Failed : LanState.Listening;
        Error = running is null ? error ?? "待ち受けを始められませんでした" : null;
        Changed?.Invoke();
    }

    /// <summary>オン・オフを保存して当てる。保存に失敗したら元に戻して false。</summary>
    public bool SetEnabled(bool on) => Change(s => s.Enabled = on, s => s.Enabled, (s, v) => s.Enabled = v);

    /// <summary>ポートを保存して当てる(範囲は呼び側が寄せる)。保存に失敗したら元に戻して false。</summary>
    public bool SetPort(int port) =>
        Change(s => s.Port = Math.Clamp(port, RemoteSettings.MinPort, RemoteSettings.MaxPort), s => s.Port, (s, v) => s.Port = v);

    /// <summary>合言葉を作り直す(前の URL は使えなくなる)。保存に失敗したら元に戻して false。</summary>
    public bool RegenerateToken()
    {
        var ok = Change(s => s.Token = RemoteToken.Create(), s => s.Token, (s, v) => s.Token = v);
        if (ok)
        {
            _log.Information("LAN で見る画面の合言葉を作り直しました");
        }
        return ok;
    }

    private bool Change<T>(Action<RemoteSettings> apply, Func<RemoteSettings, T> read, Action<RemoteSettings, T> restore)
    {
        var s = _settings();
        var before = read(s);
        apply(s);
        if (!_save())
        {
            restore(_settings(), before);
            Changed?.Invoke();
            return false;
        }
        Apply();
        return true;
    }

    private void Stop()
    {
        _running?.Dispose();
        _running = null;
        _runningWith = null;
    }

    /// <summary>この PC の LAN の IPv4 のアドレス(動いている口の、プライベートとリンクローカルの物)。</summary>
    public static IReadOnlyList<IPAddress> ReadLocalAddresses()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(u => u.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && RemotePeer.IsAllowed(a))
                .Distinct()];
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
        Stop();
    }
}
