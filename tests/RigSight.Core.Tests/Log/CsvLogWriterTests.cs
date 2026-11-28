// CsvLogWriter の試験: CSV の形(AC-11)・切り替え(AC-12)・削除(AC-13)・対象(AC-41)・flush(AC-42)・古い取得(AC-44)・停止と再開(E-9・E-10)。
using System.Globalization;
using System.Text;
using RigSight.Core.Log;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Tests.Log;

public sealed class CsvLogWriterTests
{
    private static string Utc(DateTime t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    private static string Local(DateTime t) => t.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture);

    [Fact]
    public void Write_FirstRows_MatchSpecBytesAndText()
    {
        using var env = new LogTestEnv();
        env.Settings.Target = LogTarget.Selected;
        env.Settings.Selected = [LogTestEnv.Temp.Identifier, LogTestEnv.Load.Identifier, LogTestEnv.GpuTemp.Identifier, LogTestEnv.Fan.Identifier];
        env.Directory.Aliases[LogTestEnv.GpuTemp] = "CPU Package"; // 同じ見出しになる
        env.Directory.Aliases[LogTestEnv.Fan] = "a,\"b\"";
        env.Configure();
        var at = env.Time.UtcNow;
        env.Sample(new() { [LogTestEnv.Temp] = 65.2, [LogTestEnv.Load] = null, [LogTestEnv.GpuTemp] = 46.04, [LogTestEnv.Fan] = 1200.4 });
        env.Writer.Flush();

        var bytes = SharedFile.ReadAllBytes(env.CsvFiles().Single());
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        Assert.Equal(
            "UTC,ローカル時刻,CPU Package [°C],CPU Total [%],CPU Package [°C] (2),\"a,\"\"b\"\" [RPM]\"\r\n" +
            $"{Utc(at)},{Local(at)},65.2,,46.0,1200\r\n", text);
        Assert.Equal("2026-10-27T04:08:49Z", Utc(at));
        Assert.DoesNotContain("\n", text.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Write_CommaDecimalCulture_UsesPeriod()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            using var env = new LogTestEnv();
            env.Configure();
            env.Sample();
            env.Writer.Flush();
            Assert.EndsWith(",65.2,12.5,46.0", env.Lines(env.CsvFiles().Single())[1], StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    public static TheoryData<SensorKind, double?, string> Values => new()
    {
        { SensorKind.Temperature, 65.25, "65.3" },
        { SensorKind.Temperature, -0.04, "0.0" },
        { SensorKind.Load, 99.94, "99.9" },
        { SensorKind.Clock, 4210.5, "4211" },
        { SensorKind.Voltage, 0.96249, "0.962" },
        { SensorKind.Current, 1.234, "1.23" },
        { SensorKind.Power, 75.85, "75.9" },
        { SensorKind.Fan, 1392.4, "1392" },
        { SensorKind.Control, 48.6, "49" },
        { SensorKind.Level, 87.25, "87.3" },
        { SensorKind.Data, 24.186, "24.19" },
        { SensorKind.SmallData, 1456.4, "1456" },
        { SensorKind.Throughput, 716849152.04, "716849152.0" },
        { SensorKind.Frequency, 59.9, "60" },
        { SensorKind.Factor, 1.23456, "1.235" },
        { SensorKind.TimeSpan, 3725.5, "3725.5" },
        { SensorKind.Other, 1.26, "1.3" },
        { SensorKind.Temperature, null, "" },
        { SensorKind.Temperature, double.NaN, "" },
        { SensorKind.Power, double.PositiveInfinity, "" },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void AppendValue_Kind_RoundsToSpecDigits(SensorKind kind, double? value, string expected)
    {
        var sb = new StringBuilder();
        CsvFormat.AppendValue(sb, kind, value);
        Assert.Equal(expected, sb.ToString());
    }

    [Theory]
    [InlineData(SensorKind.Temperature, "°C")]
    [InlineData(SensorKind.Throughput, "B/s")]
    [InlineData(SensorKind.TimeSpan, "s")]
    [InlineData(SensorKind.Data, "GB")]
    [InlineData(SensorKind.SmallData, "MB")]
    [InlineData(SensorKind.Factor, "")]
    [InlineData(SensorKind.Other, "")]
    public void Unit_Kind_MatchesTable(SensorKind kind, string unit) => Assert.Equal(unit, CsvFormat.Unit(kind));

    [Fact]
    public void Header_NoUnit_IsNameOnly() => Assert.Equal("係数", CsvFormat.Header("係数", ""));

    [Fact]
    public void Meta_Written_MatchesSpecShape()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Sample();
        var csv = env.CsvFiles().Single();
        var metaPath = Path.ChangeExtension(csv, null) + ".meta.json";
        var bytes = File.ReadAllBytes(metaPath);
        Assert.NotEqual(0xEF, bytes[0]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.Contains("\"schemaVersion\": 1", text, StringComparison.Ordinal);
        Assert.Contains("\"startedAtUtc\": \"2026-10-27T04:08:49Z\"", text, StringComparison.Ordinal);
        Assert.Contains("\"logIntervalSeconds\": 5", text, StringComparison.Ordinal);
        Assert.Contains("\"header\": \"CPU Package [°C]\"", text, StringComparison.Ordinal);
        Assert.Contains("\"key\": \"/intelcpu/0/temperature/0\"", text, StringComparison.Ordinal);
        Assert.Contains("\"kind\": \"Temperature\"", text, StringComparison.Ordinal);
        Assert.Contains("\"unit\": \"°C\"", text, StringComparison.Ordinal);
        Assert.Contains("\"device\": \"Gpu\"", text, StringComparison.Ordinal);
        Assert.Equal("rigsight_" + env.Time.UtcNow.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv", Path.GetFileName(csv));
    }

    // AC-41
    [Theory]
    [InlineData(LogTarget.Representatives, "CPU Package [°C],CPU Total [%],GPU Core [°C]")]
    [InlineData(LogTarget.All, "CPU Package [°C],CPU Total [%],CPU Core #1 [MHz],GPU Core [°C],Fan #1 [RPM]")]
    [InlineData(LogTarget.Selected, "Fan #1 [RPM],CPU Package [°C]")]
    public void Columns_Target_FollowsSetting(LogTarget target, string headers)
    {
        using var env = new LogTestEnv();
        env.Settings.Target = target;
        // 役割の ID とその鍵の両方・一覧に無い鍵・未割り当ての役割は1列か0列になる
        env.Settings.Selected = [LogTestEnv.Fan.Identifier, "Cpu.Temperature", LogTestEnv.Temp.Identifier, "/nope/0", "Memory.Load"];
        env.Configure();
        env.Sample();
        env.Writer.Flush();
        Assert.Equal("UTC,ローカル時刻," + headers, env.Lines(env.CsvFiles().Single())[0]);
    }

    // AC-12
    [Fact]
    public void Rotate_Restart_StartsNewFile()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(2);
        env.Restart();
        env.Configure();
        env.Rows(2);
        Assert.Equal(2, env.CsvFiles().Length);
    }

    [Fact]
    public void Rotate_RestartSameSecond_DoesNotStop()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Sample();
        env.Restart();
        env.Configure();
        env.Sample();
        Assert.Equal(LogStateKind.Running, env.Writer.State.Kind);
        Assert.Equal(2, env.CsvFiles().Length);
    }

    [Fact]
    public void Rotate_LocalMidnight_StartsNewFile()
    {
        var midnight = new DateTime(2026, 10, 28, 0, 0, 0, DateTimeKind.Local).ToUniversalTime();
        using var env = new LogTestEnv(midnight.AddSeconds(-10));
        env.Configure();
        env.Rows(2); // -10s, -5s
        Assert.Single(env.CsvFiles());
        env.Rows(1); // 0:00
        env.Writer.Flush();
        var files = env.CsvFiles();
        Assert.Equal(2, files.Length);
        Assert.EndsWith("rigsight_20261028-000000.csv", files[1], StringComparison.Ordinal);
        Assert.Equal(3, env.Lines(files[0]).Length);
        Assert.Equal(2, env.Lines(files[1]).Length);
    }

    [Fact]
    public void Rotate_ColumnsChange_StartsNewFile()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(1);
        env.Settings.Target = LogTarget.All;
        env.Configure();
        env.Rows(1);
        Assert.Equal(2, env.CsvFiles().Length);
    }

    [Fact]
    public void Rotate_AliasChangeOnly_KeepsFileAndHeader()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(1);
        env.Directory.Aliases[LogTestEnv.Temp] = "CPU 温度";
        env.Configure();
        env.Rows(1);
        env.Writer.Flush();
        var csv = env.CsvFiles().Single();
        Assert.StartsWith("UTC,ローカル時刻,CPU Package [°C],", env.Lines(csv)[0], StringComparison.Ordinal);
        Assert.Equal(3, env.Lines(csv).Length);
    }

    [Fact]
    public void Rotate_AfterAliasChange_NextFileUsesNewAlias()
    {
        var midnight = new DateTime(2026, 10, 28, 0, 0, 0, DateTimeKind.Local).ToUniversalTime();
        using var env = new LogTestEnv(midnight.AddSeconds(-10));
        env.Configure();
        env.Rows(1);
        env.Directory.Aliases[LogTestEnv.Temp] = "CPU 温度";
        env.Configure();
        env.Rows(2); // -5s は同じファイル、0:00 から次のファイル
        env.Writer.Flush();
        var files = env.CsvFiles();
        Assert.Equal(2, files.Length);
        Assert.StartsWith("UTC,ローカル時刻,CPU Package [°C],", env.Lines(files[0])[0], StringComparison.Ordinal);
        Assert.StartsWith("UTC,ローカル時刻,CPU 温度 [°C],", env.Lines(files[1])[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Rotate_IntervalChange_StartsNewFile()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(1);
        env.Settings.IntervalSeconds = 10;
        env.Configure();
        env.Rows(1);
        Assert.Equal(2, env.CsvFiles().Length);
    }

    [Fact]
    public void Rotate_OverMaxBytes_StartsNewFile()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Writer.MaxFileBytes = 200; // 見出し約 100 バイト + 1行 約 60 バイト
        env.Rows(4);
        env.Writer.Flush();
        var files = env.CsvFiles();
        Assert.True(files.Length >= 2, $"files={files.Length}");
        Assert.Equal(4, files.Sum(f => env.Lines(f).Length - 1));
        Assert.All(files, f => Assert.StartsWith("UTC,", env.Lines(f)[0], StringComparison.Ordinal));
    }

    // AC-13
    [Theory]
    [InlineData(30, 31, true)]
    [InlineData(30, 30, false)]
    [InlineData(30, 29, false)]
    [InlineData(0, 400, false)]
    public void Retention_OnFirstWrite_DeletesOnlyOldMatchingFiles(int days, int ageDays, bool deleted)
    {
        using var env = new LogTestEnv();
        Directory.CreateDirectory(env.LogDir);
        var stem = "rigsight_" + env.Time.UtcNow.AddDays(-ageDays).ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var csv = Path.Combine(env.LogDir, stem + ".csv");
        var meta = Path.Combine(env.LogDir, stem + ".meta.json");
        var memo = Path.Combine(env.LogDir, "memo.txt");
        var odd = Path.Combine(env.LogDir, "rigsight_old.csv");
        foreach (var f in new[] { csv, meta, memo, odd })
        {
            File.WriteAllText(f, "x");
        }
        env.Settings.RetentionDays = days;
        env.Configure();
        env.Sample();
        Assert.Equal(!deleted, File.Exists(csv));
        Assert.Equal(!deleted, File.Exists(meta));
        Assert.True(File.Exists(memo));
        Assert.True(File.Exists(odd));
    }

    [Fact]
    public void Retention_AtMidnight_DeletesAgain()
    {
        var midnight = new DateTime(2026, 10, 28, 0, 0, 0, DateTimeKind.Local).ToUniversalTime();
        using var env = new LogTestEnv(midnight.AddSeconds(-5));
        env.Settings.RetentionDays = 1;
        env.Configure();
        env.Rows(1);
        // 起動の削除の後に置いた、0:00 の時点で 1 日より古くなるファイル
        var old = Path.Combine(env.LogDir, "rigsight_20261026-235959.csv");
        File.WriteAllText(old, "x");
        env.Rows(1);
        Assert.False(File.Exists(old));
    }

    [Fact]
    public void Retention_LockedFile_SkippedAndLogged()
    {
        using var env = new LogTestEnv();
        Directory.CreateDirectory(env.LogDir);
        var locked = Path.Combine(env.LogDir, "rigsight_20260101-000000.csv");
        var other = Path.Combine(env.LogDir, "rigsight_20260101-000000.meta.json");
        File.WriteAllText(locked, "x");
        File.WriteAllText(other, "x");
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            env.Configure();
            env.Sample();
        }
        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(other));
        Assert.Contains(env.Sink.Events, e => e.MessageTemplate.Text.Contains("消せませんでした", StringComparison.Ordinal));
        Assert.Equal(LogStateKind.Running, env.Writer.State.Kind);
    }

    // AC-42
    [Fact]
    public void Flush_After9Seconds_NotInFile_After10Seconds_InFile()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Sample();
        var csv = env.CsvFiles().Single();
        Assert.Single(env.Lines(csv)); // 見出しだけ
        env.Time.AdvanceSeconds(9);
        env.Writer.Tick();
        Assert.Single(env.Lines(csv));
        env.Time.AdvanceSeconds(1);
        env.Writer.Tick();
        Assert.Equal(2, env.Lines(csv).Length);
    }

    [Fact]
    public void Flush_OnDispose_WritesRemainder()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(2);
        var csv = env.CsvFiles().Single();
        Assert.Single(env.Lines(csv));
        env.Writer.Dispose();
        Assert.Equal(3, env.Lines(csv).Length);
        env.Sample(); // 後から呼ばれても何もしない
        Assert.Equal(3, env.Lines(csv).Length);
    }

    [Fact]
    public void Rows_SamplesEverySecond_OneRowPerLogInterval()
    {
        using var env = new LogTestEnv();
        env.Configure();
        for (var i = 0; i <= 20; i++)
        {
            env.Sample();
            env.Time.AdvanceSeconds(1);
        }
        env.Writer.Flush();
        var lines = env.Lines(env.CsvFiles().Single());
        Assert.Equal(5, lines.Length - 1); // 0・5・10・15・20 秒
    }

    [Fact]
    public void Rows_SameBatchTwice_WrittenOnce()
    {
        using var env = new LogTestEnv { SamplingMs = 5000 }; // 古さの上限 10 秒
        env.Configure();
        var batch = new SampleBatch(env.Time.UtcNow, new Dictionary<SensorKey, double?> { [LogTestEnv.Temp] = 1 });
        env.Writer.OnSample(batch);
        env.Time.AdvanceSeconds(6); // 次の行の時刻だが、新しい取得はまだ来ていない
        env.Writer.Tick();
        env.Writer.Flush();
        Assert.Equal(2, env.Lines(env.CsvFiles().Single()).Length);
    }

    // AC-44
    [Theory]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void Rows_BatchAge_WrittenOnlyWithinTwoIntervals(int ageMs, bool written)
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Writer.OnSample(new SampleBatch(env.Time.UtcNow.AddMilliseconds(-ageMs),
            new Dictionary<SensorKey, double?> { [LogTestEnv.Temp] = 1 }));
        env.Writer.Flush();
        var rows = env.CsvFiles().Sum(f => env.Lines(f).Length - 1);
        Assert.Equal(written ? 1 : 0, rows);
    }

    [Fact]
    public void State_DisabledOrPaused_WritesNothing()
    {
        using var env = new LogTestEnv();
        env.Settings.Enabled = false;
        env.Configure();
        env.Rows(2);
        Assert.Equal(LogStateKind.Disabled, env.Writer.State.Kind);
        Assert.Empty(env.CsvFiles());

        env.Settings.Enabled = true;
        env.Configure();
        env.Writer.Paused = true;
        env.Rows(2);
        Assert.Equal(LogStateKind.Paused, env.Writer.State.Kind);
        Assert.Empty(env.CsvFiles());

        env.Writer.Paused = false;
        env.Rows(1);
        Assert.Equal(LogStateKind.Running, env.Writer.State.Kind);
        Assert.Single(env.CsvFiles());
        Assert.Equal(env.CsvFiles()[0], env.Writer.State.CurrentFile);
    }

    [Fact]
    public void Folder_Missing_IsCreated()
    {
        using var env = new LogTestEnv();
        env.Settings.Folder = Path.Combine(env.Dir.Path, "a", "b");
        env.Configure();
        env.Sample();
        Assert.Single(Directory.GetFiles(env.Settings.Folder, "*.csv"));
    }

    // E-9・E-10
    [Fact]
    public void Stop_FolderBlocked_StopsAndRetriesEveryFiveMinutes()
    {
        using var env = new LogTestEnv();
        var blocker = Path.Combine(env.Dir.Path, "blocked");
        File.WriteAllText(blocker, "x"); // フォルダの位置にファイルがあると作れない
        env.Settings.Folder = Path.Combine(blocker, "logs");
        var states = new List<LogState>();
        env.Writer.StateChanged += states.Add;
        env.Configure();
        env.Sample();
        Assert.Equal(new LogState(LogStateKind.Stopped, "フォルダを作れません", null), env.Writer.State);

        env.Time.AdvanceSeconds(4 * 60 + 59);
        env.Sample();
        Assert.Equal(LogStateKind.Stopped, env.Writer.State.Kind);
        Assert.Equal(1, states.Count(s => s.Kind == LogStateKind.Stopped)); // 同じ理由で重ねて知らせない

        File.Delete(blocker);
        env.Time.AdvanceSeconds(1);
        env.Sample();
        Assert.Equal(LogStateKind.Running, env.Writer.State.Kind);
        Assert.NotNull(env.Writer.State.CurrentFile);
        Assert.Equal(LogStateKind.Running, states[^1].Kind);
        Assert.Single(Directory.GetFiles(env.Settings.Folder, "*.csv"));
    }

    [Fact]
    public void Stop_StillFailingAtRetry_StaysStoppedUntilNextRetry()
    {
        using var env = new LogTestEnv();
        var blocker = Path.Combine(env.Dir.Path, "blocked");
        File.WriteAllText(blocker, "x");
        env.Settings.Folder = Path.Combine(blocker, "logs");
        env.Configure();
        env.Sample();
        env.Time.AdvanceSeconds(300);
        env.Sample();
        Assert.Equal(LogStateKind.Stopped, env.Writer.State.Kind);
        File.Delete(blocker);
        env.Time.AdvanceSeconds(299);
        env.Sample();
        Assert.Equal(LogStateKind.Stopped, env.Writer.State.Kind);
        env.Time.AdvanceSeconds(1);
        env.Sample();
        Assert.Equal(LogStateKind.Running, env.Writer.State.Kind);
    }

    public static TheoryData<Exception, string> Reasons => new()
    {
        { new UnauthorizedAccessException("denied"), "アクセス拒否" },
        { new IOException("full", unchecked((int)0x80070070)), "容量不足" },
        { new IOException("full", unchecked((int)0x80070027)), "容量不足" },
        { new IOException("first\r\nsecond"), "first" },
    };

    [Theory]
    [MemberData(nameof(Reasons))]
    public void StopReason_Exception_IsShortJapanese(Exception ex, string expected) =>
        Assert.Equal(expected, CsvLogWriter.StopReason(ex));
}
