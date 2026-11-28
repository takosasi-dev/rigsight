// ログの試験の共通の舞台: 一時フォルダ・偽の時計・偽の一覧・書き手をまとめ、取得を1回ずつ流す。
using RigSight.Core.Infra;
using RigSight.Core.Log;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using RigSight.Core.Tests.Support;
using Serilog;

namespace RigSight.Core.Tests.Log;

internal sealed class LogTestEnv : IDisposable
{
    public static readonly SensorKey Temp = new("/intelcpu/0/temperature/0");
    public static readonly SensorKey Load = new("/intelcpu/0/load/0");
    public static readonly SensorKey Clock = new("/intelcpu/0/clock/1");
    public static readonly SensorKey GpuTemp = new("/gpu-nvidia/0/temperature/0");
    public static readonly SensorKey Fan = new("/lpc/0/fan/0");

    public LogTestEnv(DateTime? startUtc = null)
    {
        Time = new FakeClock(startUtc);
        Paths = new AppPaths(Dir.Path);
        Directory = new FakeDirectory(
        [
            FakeDirectory.Info(Temp.Identifier, "CPU Package", SensorKind.Temperature),
            FakeDirectory.Info(Load.Identifier, "CPU Total", SensorKind.Load),
            FakeDirectory.Info(Clock.Identifier, "CPU Core #1", SensorKind.Clock),
            FakeDirectory.Info(GpuTemp.Identifier, "GPU Core", SensorKind.Temperature, DeviceKind.Gpu),
            FakeDirectory.Info(Fan.Identifier, "Fan #1", SensorKind.Fan, DeviceKind.Motherboard),
        ]);
        Directory.Roles["Cpu.Temperature"] = Temp;
        Directory.Roles["Cpu.Load"] = Load;
        Directory.Roles["Gpu.Temperature"] = GpuTemp;
        Logger = new LoggerConfiguration().WriteTo.Sink(Sink).CreateLogger();
        Writer = new CsvLogWriter(Paths, Time, Logger);
    }

    public TempDir Dir { get; } = new();
    public FakeClock Time { get; }
    public AppPaths Paths { get; }
    public FakeDirectory Directory { get; }
    public ListSink Sink { get; } = new();
    public ILogger Logger { get; }
    public CsvLogWriter Writer { get; private set; }
    public LogSettings Settings { get; } = new();
    public int SamplingMs { get; set; } = 1000;
    public string LogDir => Paths.DefaultLogFolder;

    public void Configure() => Writer.Configure(Settings, Directory, SamplingMs);

    /// <summary>今の時刻の取得を1回流す。値を省いた鍵は 1 から始まる決まった値。</summary>
    public void Sample(Dictionary<SensorKey, double?>? values = null)
    {
        values ??= new()
        {
            [Temp] = 65.2, [Load] = 12.5, [Clock] = 4210, [GpuTemp] = 46.0, [Fan] = 1200,
        };
        Writer.OnSample(new SampleBatch(Time.UtcNow, values));
    }

    /// <summary>ログ間隔ごとに1回ずつ取得して n 行を書く。</summary>
    public void Rows(int n, Func<int, Dictionary<SensorKey, double?>>? values = null)
    {
        for (var i = 0; i < n; i++)
        {
            Sample(values?.Invoke(i));
            Time.AdvanceSeconds(Settings.IntervalSeconds);
        }
    }

    public void Restart()
    {
        Writer.Dispose();
        Writer = new CsvLogWriter(Paths, Time, Logger);
    }

    public string[] CsvFiles() =>
        System.IO.Directory.Exists(LogDir)
            ? [.. System.IO.Directory.GetFiles(LogDir, "*.csv").OrderBy(p => p, StringComparer.Ordinal)]
            : [];

    public string[] Lines(string csv) =>
        SharedFile.ReadAllText(csv).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    public void Dispose()
    {
        Writer.Dispose();
        (Logger as IDisposable)?.Dispose();
        Dir.Dispose();
    }
}
