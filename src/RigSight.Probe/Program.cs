// Phase 0 の採取用コンソール。センサー・WMI・プロセスの一覧・電源の状態を読んで出すだけで、何も変えない。
// 管理者は要求しない(管理者で走らせるかは起動するターミナルで決める)。
using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using RigSight.Core.Fps;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using RigSight.Sensors;
using RigSight.Sensors.Fps;
using RigSight.Sensors.Native;
using Serilog;
using Serilog.Core;

Console.OutputEncoding = Encoding.UTF8;
var json = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
ILogger log = Logger.None;

if (args.Length == 0)
{
    return Usage();
}

try
{
    return args[0] switch
    {
        "dump" => Dump(Option(args, "--out")),
        "diff" when args.Length == 3 => Diff(args[1], args[2]),
        "bench" => Bench(IntOption(args, "--count", 300), IntOption(args, "--interval", 1000)),
        "wmi" => Wmi(),
        "procs" => Procs(IntOption(args, "--count", 5)),
        "power" => Power(),
        "fps" => Fps(IntOption(args, "--seconds", 10)),
        _ => Usage(),
    };
}
catch (FormatException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

int Usage()
{
    Console.Error.WriteLine("使い方: probe dump [--out <path>] | diff <a.json> <b.json> | bench --count <n> --interval <ms> | wmi | procs [--count 5] | power | fps [--seconds 10]");
    return 2;
}

static string? Option(string[] a, string name)
{
    var i = Array.IndexOf(a, name);
    return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
}

static int IntOption(string[] a, string name, int fallback) =>
    Option(a, name) is { } s ? int.Parse(s, CultureInfo.InvariantCulture) : fallback;

static bool IsAdmin()
{
    using var identity = WindowsIdentity.GetCurrent();
    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
}

int Dump(string? outPath)
{
    using var source = new LhmSensorSource(log);
    var statuses = source.Open();
    var batch = source.Read(DateTime.UtcNow);
    var pawn = new StaticInfoReader(log).ReadPawnIo();
    var doc = new
    {
        takenAtUtc = batch.UtcAt,
        isAdmin = IsAdmin(),
        pawnIoInstalled = pawn.Installed,
        pawnIoVersion = pawn.Version,
        devices = statuses.Select(s => new { device = s.Device.ToString(), opened = s.Opened, error = s.ErrorFirstLine }),
        counts = Enum.GetValues<DeviceKind>().ToDictionary(d => d.ToString(), d => source.Sensors.Count(s => s.Device == d)),
        sensors = source.Sensors.Select(s => new
        {
            device = s.Device.ToString(),
            hardwareType = s.HardwareType,
            hardwareName = s.HardwareName,
            hardwareIdentifier = s.HardwareIdentifier,
            identifier = s.Key.Identifier,
            name = s.LhmName,
            sensorType = s.LhmSensorType,
            index = s.Index,
            value = batch.Values.GetValueOrDefault(s.Key),
        }),
    };
    var path = outPath ?? Path.Combine("probe-out", $"dump_{DateTime.UtcNow.ToLocalTime():yyyyMMdd-HHmmss}.json");
    var dir = Path.GetDirectoryName(Path.GetFullPath(path));
    if (!string.IsNullOrEmpty(dir))
    {
        Directory.CreateDirectory(dir);
    }
    File.WriteAllText(path, JsonSerializer.Serialize(doc, json), new UTF8Encoding(false));

    Console.WriteLine($"管理者: {(doc.isAdmin ? "はい" : "いいえ")} / PawnIO: {(pawn.Installed ? $"導入済み {pawn.Version}" : "未導入")}");
    foreach (var s in statuses)
    {
        var count = source.Sensors.Count(x => x.Device == s.Device);
        Console.WriteLine($"{s.Device,-12} {(s.Opened ? "成功" : "失敗")} センサー {count,3} 個{(s.ErrorFirstLine is null ? "" : "  " + s.ErrorFirstLine)}");
    }
    Console.WriteLine($"書き出し先: {path}");
    return statuses.All(s => s.Opened) ? 0 : 1;
}

int Diff(string a, string b)
{
    HashSet<string> Load(string p)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(p));
        return [.. doc.RootElement.GetProperty("sensors").EnumerateArray().Select(e => e.GetProperty("identifier").GetString()!)];
    }
    var setA = Load(a);
    var setB = Load(b);
    var onlyA = setA.Except(setB).Order(StringComparer.Ordinal).ToList();
    var onlyB = setB.Except(setA).Order(StringComparer.Ordinal).ToList();
    Console.WriteLine($"{a}: {setA.Count} 個 / {b}: {setB.Count} 個");
    Console.WriteLine($"1つ目にだけある Identifier: {onlyA.Count} 個");
    onlyA.ForEach(x => Console.WriteLine("  " + x));
    Console.WriteLine($"2つ目にだけある Identifier: {onlyB.Count} 個");
    onlyB.ForEach(x => Console.WriteLine("  " + x));
    return 0;
}

int Bench(int count, int intervalMs)
{
    if (count < 1 || intervalMs < 0)
    {
        return Usage();
    }
    using var source = new LhmSensorSource(log);
    var statuses = source.Open();
    var kinds = Enum.GetValues<DeviceKind>();
    var times = kinds.ToDictionary(k => k, _ => new List<double>(count));
    var total = new List<double>(count);
    for (var i = 0; i < count; i++)
    {
        var started = Stopwatch.GetTimestamp();
        double sum = 0;
        foreach (var kind in kinds)
        {
            var t0 = Stopwatch.GetTimestamp();
            source.UpdateDevice(kind);
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            times[kind].Add(ms);
            sum += ms;
        }
        total.Add(sum);
        var rest = intervalMs - (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (rest > 0 && i + 1 < count)
        {
            Thread.Sleep(rest);
        }
    }
    static string Row(List<double> v)
    {
        var s = v.Order().ToList();
        double P(double p) => s[Math.Min(s.Count - 1, (int)Math.Ceiling(p * s.Count) - 1)];
        return string.Create(CultureInfo.InvariantCulture, $"{P(0.50):F1} / {P(0.95):F1} / {s[^1]:F1}");
    }
    Console.WriteLine($"管理者: {(IsAdmin() ? "はい" : "いいえ")} / 回数 {count} / 間隔 {intervalMs} ms / 値は p50 / p95 / 最大(ms)");
    Console.WriteLine("| 区分 | 値 |");
    Console.WriteLine("|---|---|");
    foreach (var kind in kinds)
    {
        var opened = statuses.First(s => s.Device == kind).Opened;
        Console.WriteLine($"| {kind} | {(opened ? Row(times[kind]) : "開けませんでした")} |");
    }
    Console.WriteLine($"| 全部(1回の取得) | {Row(total)} |");
    return statuses.All(s => s.Opened) ? 0 : 1;
}

int Wmi()
{
    var reader = new StaticInfoReader(log);
    var info = reader.Read();
    var drivers = reader.ReadPawnIoDrivers();
    var pawn = reader.ReadPawnIo();
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        info,
        pawnIo = new { pawn.Installed, pawn.Version, drivers = drivers.Select(d => new { d.Name, d.State }) },
    }, json));
    return info.Errors.Count == 0 ? 0 : 1;
}

int Procs(int count)
{
    var source = new SystemProcesses();
    var first = source.Snapshot().ToDictionary(p => p.Pid);
    var t0 = Stopwatch.GetTimestamp();
    Thread.Sleep(2000);
    var second = source.Snapshot();
    var seconds = Stopwatch.GetElapsedTime(t0).TotalSeconds;
    var cpus = Environment.ProcessorCount;

    var byCpu = second
        .Where(p => p.Pid != 0 && first.ContainsKey(p.Pid))
        .Select(p => (p, pct: (p.CpuTime100ns - first[p.Pid].CpuTime100ns) / 1e7 / seconds / cpus * 100))
        .OrderByDescending(x => x.pct).Take(count);
    Console.WriteLine($"プロセス {second.Count} 個 / 論理 CPU {cpus} 個 / 間隔 {seconds:F2} 秒");
    Console.WriteLine("| CPU 使用率の上位 | PID | CPU % | CPU 時間(秒) |");
    Console.WriteLine("|---|---|---|---|");
    foreach (var (p, pct) in byCpu)
    {
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| {p.Name} | {p.Pid} | {pct:F1} | {p.CpuTime100ns / 1e7:F1} |"));
    }
    Console.WriteLine("| ワーキングセットの上位 | PID | MB |");
    Console.WriteLine("|---|---|---|");
    foreach (var p in second.OrderByDescending(p => p.WorkingSetBytes).Take(count))
    {
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| {p.Name} | {p.Pid} | {p.WorkingSetBytes / 1048576.0:F0} |"));
    }
    return 0;
}

int Power()
{
    var (line, battery) = PowerStatusReader.ReadRaw();
    Console.WriteLine($"PowerLineStatus: {line}");
    Console.WriteLine($"BatteryChargeStatus: {battery}");
    return 0;
}

// N 秒のあいだ本物の ETW を読み、プロセスごと・層ごとの枚数と、選ばれた対象・FPS を JSON で出す。
// 測れない時(管理者でない等)も落ちずに理由の JSON を出し、0 で終わる。
int Fps(int seconds)
{
    if (seconds is < 1 or > 600)
    {
        return Usage();
    }
    using var inner = new EtwPresentFeed(log);
    var feed = new CountingFeed(inner);
    var processes = new SystemProcesses();
    var meter = new FpsMeter(feed, processes, log);
    meter.Configure(new FpsSettings { Enabled = true });
    var samples = new List<object>();
    meter.Collect(DateTime.UtcNow);
    if (meter.State == PresentFeedState.Running)
    {
        for (var i = 0; i < seconds; i++)
        {
            Thread.Sleep(1000);
            meter.Collect(DateTime.UtcNow);
            var values = new Dictionary<SensorKey, double?>();
            meter.AddTo(values);
            samples.Add(new
            {
                second = i + 1,
                target = meter.TargetName,
                fps = Round(values.GetValueOrDefault(RigSight.Core.Catalog.RoleIds.SyntheticKey(RigSight.Core.Catalog.RoleIds.FpsCurrent))),
                low1 = Round(values.GetValueOrDefault(RigSight.Core.Catalog.RoleIds.SyntheticKey(RigSight.Core.Catalog.RoleIds.FpsLow1))),
                frameTimeMs = Round(values.GetValueOrDefault(RigSight.Core.Catalog.RoleIds.SyntheticKey(RigSight.Core.Catalog.RoleIds.FpsFrameTime))),
            });
        }
    }
    var names = SafeNames(processes);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        available = meter.State == PresentFeedState.Running,
        isAdmin = IsAdmin(),
        reason = meter.ErrorFirstLine,
        session = EtwPresentFeed.SessionName,
        seconds,
        ignoredEvents = inner.Ignored,
        processes = feed.Counts
            .OrderByDescending(p => p.Value.Sum())
            .Select(p => new
            {
                pid = p.Key,
                name = names.GetValueOrDefault(p.Key),
                dxgi = p.Value[(int)PresentRuntime.Dxgi],
                d3d9 = p.Value[(int)PresentRuntime.D3D9],
                kernel = p.Value[(int)PresentRuntime.Kernel],
            }),
        samples,
    }, json));
    return 0;
}

static double? Round(double? v) => v is { } x ? Math.Round(x, 2) : null;

static Dictionary<long, string> SafeNames(SystemProcesses processes)
{
    try
    {
        return processes.Snapshot().GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => g.First().Name);
    }
    catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException)
    {
        Console.Error.WriteLine(ex.Message);
        return [];
    }
}

/// <summary>取得元を包み、通った記録をプロセスごと・層ごとに数える(Probe の表のため)。</summary>
sealed class CountingFeed(IPresentFeed inner) : IPresentFeed
{
    public Dictionary<long, int[]> Counts { get; } = [];
    public PresentFeedState State => inner.State;
    public string? ErrorFirstLine => inner.ErrorFirstLine;
    public bool Start() => inner.Start();
    public void Stop() => inner.Stop();
    public void Dispose() => inner.Dispose();

    public void Drain(List<PresentEvent> into)
    {
        var from = into.Count;
        inner.Drain(into);
        for (var i = from; i < into.Count; i++)
        {
            var e = into[i];
            if (!Counts.TryGetValue(e.ProcessId, out var c))
            {
                Counts[e.ProcessId] = c = new int[3];
            }
            c[(int)e.Runtime]++;
        }
    }
}
