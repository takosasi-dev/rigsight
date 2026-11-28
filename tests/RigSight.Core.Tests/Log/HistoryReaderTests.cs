// HistoryReader の試験: 読み戻し(AC-14)・線の切れ目(AC-15・E-27)・読めないログ・7 日の上限(E-12)・散布図(AC-91・E-48)・速さ(NFR-5)。
using System.Diagnostics;
using System.Text;
using RigSight.Core.Log;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.Core.Tests.Log;

public sealed class HistoryReaderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static HistoryResult ReadAll(LogTestEnv env, params SensorKey[] keys) =>
        HistoryReader.Read(env.LogDir, env.Time.UtcNow.AddDays(-6), env.Time.UtcNow.AddDays(1), keys, ct: Ct);

    private static Dictionary<SensorKey, double?> Temp(int i) => new() { [LogTestEnv.Temp] = 60 + i, [LogTestEnv.Load] = 10 };

    // AC-14
    [Fact]
    public void Read_WrittenCsv_ReturnsColumnsByMetaKey()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(3, i => new() { [LogTestEnv.Temp] = 60.04 + i, [LogTestEnv.Load] = i == 1 ? null : 10.0 * i, [LogTestEnv.GpuTemp] = 40 });
        env.Writer.Flush(); // 書き手は開いたまま

        var result = ReadAll(env, LogTestEnv.Load, new SensorKey("/nope/0"), LogTestEnv.Temp);
        Assert.False(result.RangeTooLong);
        Assert.Empty(result.UnreadableFiles);
        Assert.Equal(0, result.SkippedRows);
        Assert.Equal(2, result.Series.Count);
        var load = result.Series.Single(s => s.Column.Key == LogTestEnv.Load);
        var temp = result.Series.Single(s => s.Column.Key == LogTestEnv.Temp);
        Assert.Equal([0.0, double.NaN, 20.0], load.Values);
        Assert.Equal([60.0, 61.0, 62.0], temp.Values);
        Assert.Equal("CPU Package [°C]", temp.Column.Header);
        Assert.Equal(SensorKind.Temperature, temp.Column.Kind);
        Assert.Equal("°C", temp.Column.Unit);
        Assert.Equal(DeviceKind.Cpu, temp.Column.Device);
        Assert.Equal(new DateTime(2026, 10, 27, 4, 8, 59, DateTimeKind.Utc), temp.TimesUtc[2]);
        Assert.All(temp.TimesUtc, t => Assert.Equal(DateTimeKind.Utc, t.Kind));
    }

    [Theory]
    [InlineData("2026-10-27T04:0", 1)]          // 時刻が途中で切れた
    [InlineData("2026-10-27T04:09:04Z,2026/10/27 13:09:04,6", 1)] // 列が足りない
    [InlineData("2026-10-27T04:09:04Z,2026/10/27 13:09:04,61.0,10.0,4", 1)] // 列は揃うが改行が無い(最後の数字が欠けうる)
    public void Read_TruncatedLastLine_SkipsAndCounts(string tail, int skipped)
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(3, Temp);
        env.Writer.Dispose();
        File.AppendAllText(env.CsvFiles().Single(), tail, new UTF8Encoding(false));

        var result = ReadAll(env, LogTestEnv.Temp);
        Assert.Equal(skipped, result.SkippedRows);
        Assert.Equal(3, result.Series.Single().Values.Length);
    }

    [Fact]
    public void Read_HeaderOnlyFile_IsZeroRowsNotUnreadable()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Sample(); // ファイルを始めて見出しだけ書いた状態(行は未 flush)
        var result = ReadAll(env, LogTestEnv.Temp);
        Assert.Empty(result.UnreadableFiles);
        Assert.Empty(result.Series);
    }

    // AC-15
    [Theory]
    [InlineData(14, false)]
    [InlineData(15, false)]
    [InlineData(16, true)]
    public void Read_GapOverThreeIntervals_InsertsOneNaN(int gapSeconds, bool cut)
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(3, Temp);
        env.Time.AdvanceSeconds(gapSeconds - 5); // 最後の行から gapSeconds あける
        env.Rows(2, Temp);
        env.Writer.Flush();

        var values = ReadAll(env, LogTestEnv.Temp).Series.Single().Values;
        Assert.Equal(cut ? 1 : 0, values.Count(double.IsNaN));
        Assert.Equal(cut ? 6 : 5, values.Length);
        if (cut)
        {
            Assert.True(double.IsNaN(values[3]));
        }
    }

    // E-27
    [Fact]
    public void Read_TimeGoesBack_InsertsNaN()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(3, Temp);
        env.Time.AdvanceSeconds(-60);
        env.Rows(2, Temp);
        env.Writer.Flush();
        var values = ReadAll(env, LogTestEnv.Temp).Series.Single().Values;
        Assert.Equal(1, values.Count(double.IsNaN));
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(20, true)]
    public void Read_AcrossFiles_CutsOnlyOnGap(int gapSeconds, bool cut)
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(2, Temp);
        env.Restart();
        env.Configure();
        env.Time.AdvanceSeconds(gapSeconds - 5);
        env.Rows(2, Temp);
        env.Writer.Flush();
        Assert.Equal(2, env.CsvFiles().Length);
        var values = ReadAll(env, LogTestEnv.Temp).Series.Single().Values;
        Assert.Equal(cut ? 1 : 0, values.Count(double.IsNaN));
    }

    [Fact]
    public void Read_FiltersRowsToRange()
    {
        using var env = new LogTestEnv();
        var t0 = env.Time.UtcNow;
        env.Configure();
        env.Rows(10, Temp); // t0 .. t0+45s
        env.Writer.Flush();
        var r = HistoryReader.Read(env.LogDir, t0.AddSeconds(10), t0.AddSeconds(20), [LogTestEnv.Temp], ct: Ct);
        Assert.Equal([t0.AddSeconds(10), t0.AddSeconds(15), t0.AddSeconds(20)], r.Series.Single().TimesUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{ broken")]
    [InlineData("{\"schemaVersion\": 99, \"startedAtUtc\": \"2026-10-27T04:08:49Z\", \"logIntervalSeconds\": 5, \"columns\": []}")]
    public void Read_MetaMissingOrBroken_ListedAsUnreadable(string? metaText)
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(2, Temp);
        env.Writer.Dispose();
        var csv = env.CsvFiles().Single();
        var meta = Path.ChangeExtension(csv, null) + ".meta.json";
        if (metaText is null)
        {
            File.Delete(meta);
        }
        else
        {
            File.WriteAllText(meta, metaText);
        }
        var result = ReadAll(env, LogTestEnv.Temp);
        Assert.Equal([Path.GetFileName(csv)], result.UnreadableFiles);
        Assert.Empty(result.Series);
        Assert.True(File.Exists(csv));
        Assert.Equal(metaText is not null, File.Exists(meta)); // 読み手は改名しない
    }

    [Fact]
    public void Read_FileOutsideRange_NotOpened()
    {
        using var env = new LogTestEnv();
        Directory.CreateDirectory(env.LogDir);
        File.WriteAllText(Path.Combine(env.LogDir, "rigsight_20200101-000000.csv"), "x"); // meta が無い古いファイル
        env.Configure();
        env.Rows(2, Temp);
        env.Writer.Flush();
        var result = ReadAll(env, LogTestEnv.Temp);
        Assert.Empty(result.UnreadableFiles);
        Assert.Single(result.Series);
    }

    // E-12
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void Read_RangeOverSevenDays_RefusedWithoutReading(int extraSeconds, bool tooLong)
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(1, Temp);
        env.Writer.Flush();
        var from = env.Time.UtcNow.AddDays(-6);
        var result = HistoryReader.Read(env.LogDir, from, from.AddDays(7).AddSeconds(extraSeconds), [LogTestEnv.Temp], ct: Ct);
        Assert.Equal(tooLong, result.RangeTooLong);
        Assert.Equal(tooLong ? 0 : 1, result.Series.Count);
    }

    [Fact]
    public void Read_ProgressAndCancel_ReportFilesAndThrow()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(1, Temp);
        env.Restart();
        env.Configure();
        env.Rows(1, Temp);
        env.Writer.Flush();

        var reports = new List<(int, int)>();
        ReadAllWithProgress(env, new SyncProgress(reports.Add));
        Assert.Equal([(0, 2), (1, 2), (2, 2)], reports);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            HistoryReader.Read(env.LogDir, env.Time.UtcNow.AddDays(-1), env.Time.UtcNow, [LogTestEnv.Temp], null, cts.Token));
    }

    private static void ReadAllWithProgress(LogTestEnv env, IProgress<(int, int)> progress) =>
        HistoryReader.Read(env.LogDir, env.Time.UtcNow.AddDays(-1), env.Time.UtcNow, [LogTestEnv.Temp], progress, Ct);

    private sealed class SyncProgress(Action<(int, int)> on) : IProgress<(int, int)>
    {
        public void Report((int, int) value) => on(value);
    }

    [Fact]
    public void ColumnsInRange_TwoFilesWithDifferentColumns_ReturnsUnionByKey()
    {
        using var env = new LogTestEnv();
        env.Configure();
        env.Rows(1, Temp);
        env.Settings.Target = LogTarget.All;
        env.Configure();
        env.Rows(1, Temp);
        env.Writer.Flush();
        var cols = HistoryReader.ColumnsInRange(env.LogDir, env.Time.UtcNow.AddDays(-1), env.Time.UtcNow);
        Assert.Equal(
            [LogTestEnv.Temp, LogTestEnv.Load, LogTestEnv.GpuTemp, LogTestEnv.Clock, LogTestEnv.Fan],
            cols.Select(c => c.Key));
    }

    // AC-91
    [Fact]
    public void Scatter_30000Rows_ThinnedTo20000()
    {
        using var env = new LogTestEnv();
        env.Settings.Target = LogTarget.All;
        env.Configure();
        env.Rows(30_000, i => new() { [LogTestEnv.Temp] = 40 + i % 50, [LogTestEnv.Fan] = 800 + i % 700 });
        env.Writer.Flush();
        var r = HistoryReader.ReadScatter(env.LogDir, env.Time.UtcNow.AddDays(-5), env.Time.UtcNow, LogTestEnv.Temp, LogTestEnv.Fan, ct: Ct);
        Assert.Equal(ScatterStatus.Ok, r.Status);
        Assert.Equal(20_000, r.Points.Count);
        Assert.True(r.Points.Zip(r.Points.Skip(1)).All(p => p.First.UtcAt < p.Second.UtcAt));
    }

    [Theory]
    [InlineData(20_000, 20_000)]
    [InlineData(20_001, 20_000)]
    [InlineData(19_999, 19_999)]
    [InlineData(30_000, 20_000)]
    public void Thin_Count_CapsAtMax(int count, int expected)
    {
        var thinned = HistoryReader.Thin(Enumerable.Range(0, count).ToList(), HistoryReader.MaxScatterPoints);
        Assert.Equal(expected, thinned.Count);
        Assert.Equal(0, thinned[0]);
        Assert.Equal(thinned.Distinct().Count(), thinned.Count);
    }

    [Fact]
    public void Scatter_OnlyRowsWithBothValues()
    {
        using var env = new LogTestEnv();
        env.Settings.Target = LogTarget.All;
        env.Configure();
        env.Rows(4, i => new() { [LogTestEnv.Temp] = i == 1 ? null : 50, [LogTestEnv.Fan] = i == 2 ? null : 900 });
        env.Writer.Flush();
        var r = HistoryReader.ReadScatter(env.LogDir, env.Time.UtcNow.AddDays(-1), env.Time.UtcNow, LogTestEnv.Temp, LogTestEnv.Fan, ct: Ct);
        Assert.Equal(2, r.Points.Count);
        Assert.Equal(new ScatterPoint(r.Points[0].UtcAt, 50, 900), r.Points[0]);
    }

    [Fact]
    public void Scatter_KeyNotLogged_ReportsNotLogged()
    {
        using var env = new LogTestEnv();
        env.Configure(); // 代表センサーだけ: ファンは記録しない
        env.Rows(3, Temp);
        env.Writer.Flush();
        var r = HistoryReader.ReadScatter(env.LogDir, env.Time.UtcNow.AddDays(-1), env.Time.UtcNow, LogTestEnv.Temp, LogTestEnv.Fan, ct: Ct);
        Assert.Equal(ScatterStatus.NotLogged, r.Status);
        Assert.Empty(r.Points);
    }

    [Fact]
    public void Scatter_BothLoggedButNoRowsInRange_ReportsNoCommonRows()
    {
        using var env = new LogTestEnv();
        env.Settings.Target = LogTarget.All;
        env.Configure();
        env.Sample(); // ファイルは始まったが行はまだ流れていない
        var r = HistoryReader.ReadScatter(env.LogDir, env.Time.UtcNow.AddDays(-1), env.Time.UtcNow, LogTestEnv.Temp, LogTestEnv.Fan, ct: Ct);
        Assert.Equal(ScatterStatus.NoCommonRows, r.Status);
    }

    // E-48
    [Fact]
    public void Scatter_ValuesInDifferentFiles_ReportsNoCommonRows()
    {
        using var env = new LogTestEnv();
        env.Settings.Target = LogTarget.Selected;
        env.Settings.Selected = [LogTestEnv.Temp.Identifier];
        env.Configure();
        env.Rows(2, _ => new() { [LogTestEnv.Temp] = 50, [LogTestEnv.Fan] = 900 });
        env.Settings.Selected = [LogTestEnv.Fan.Identifier];
        env.Configure();
        env.Rows(2, _ => new() { [LogTestEnv.Temp] = 50, [LogTestEnv.Fan] = 900 });
        env.Writer.Flush();
        var r = HistoryReader.ReadScatter(env.LogDir, env.Time.UtcNow.AddDays(-1), env.Time.UtcNow, LogTestEnv.Temp, LogTestEnv.Fan, ct: Ct);
        Assert.Equal(ScatterStatus.NoCommonRows, r.Status);
    }

    // NFR-5: 7 日分(間隔 5 秒、代表センサー + α の 20 列)を 3 秒以内に読む
    [Fact]
    public void Read_SevenDaysOfFiveSecondRows_UnderThreeSeconds()
    {
        using var env = new LogTestEnv();
        Directory.CreateDirectory(env.LogDir);
        const int columns = 20;
        var keys = Enumerable.Range(0, columns).Select(i => new SensorKey($"/hw/0/temperature/{i}")).ToArray();
        var start = env.Time.UtcNow;
        const int rowsPerDay = 86_400 / 5;
        for (var day = 0; day < 7; day++)
        {
            WriteSyntheticFile(env.LogDir, start.AddDays(day), keys, rowsPerDay);
        }

        var sw = Stopwatch.StartNew();
        var r = HistoryReader.Read(env.LogDir, start, start.AddDays(7), keys, ct: Ct);
        sw.Stop();
        Assert.Equal(columns, r.Series.Count);
        Assert.Equal(7 * rowsPerDay, r.Series[0].Values.Length);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"{sw.ElapsedMilliseconds} ms");
    }

    private static void WriteSyntheticFile(string folder, DateTime startUtc, SensorKey[] keys, int rows)
    {
        var stem = "rigsight_" + startUtc.ToLocalTime().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var meta = new StringBuilder();
        meta.Append("{\"schemaVersion\":1,\"startedAtUtc\":\"").Append(startUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture))
            .Append("\",\"logIntervalSeconds\":5,\"columns\":[");
        meta.AppendJoin(',', keys.Select((k, i) => $"{{\"header\":\"T{i} [°C]\",\"key\":\"{k.Identifier}\",\"kind\":\"Temperature\",\"unit\":\"°C\",\"device\":\"Cpu\"}}"));
        meta.Append("]}");
        File.WriteAllText(Path.Combine(folder, stem + ".meta.json"), meta.ToString());

        var sb = new StringBuilder("UTC,ローカル時刻");
        foreach (var k in keys)
        {
            sb.Append(",x");
        }
        sb.Append("\r\n");
        for (var r = 0; r < rows; r++)
        {
            var t = startUtc.AddSeconds(r * 5);
            sb.Append(t.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
              .Append(t.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
            for (var c = 0; c < keys.Length; c++)
            {
                sb.Append(',').Append(40 + (r + c) % 30).Append(".5");
            }
            sb.Append("\r\n");
        }
        File.WriteAllText(Path.Combine(folder, stem + ".csv"), sb.ToString(), new UTF8Encoding(true));
    }
}
