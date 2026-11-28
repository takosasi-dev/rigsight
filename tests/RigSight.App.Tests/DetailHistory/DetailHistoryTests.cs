// 詳細と履歴の画面のロジック: 系列の見た目の割り当て(D-G2)、仕様の表の文字(9.5 の読み替え・取得できない時)、コピーの文。
using RigSight.App.Pages.Detail;
using RigSight.Core.Model;

namespace RigSight.App.Tests.DetailHistory;

public sealed class DetailHistoryTests
{
    public static TheoryData<SensorKind[], int[]> SlotCases => new()
    {
        { [SensorKind.Temperature, SensorKind.Load], [0, 1] },
        // 温度を2本目に足しても温度の線、使用率を1本目に足しても使用率の線
        { [SensorKind.Load, SensorKind.Temperature], [1, 0] },
        // 温度が2本: 2本目の温度は Series3
        { [SensorKind.Temperature, SensorKind.Temperature, SensorKind.Load], [0, 2, 1] },
        // 温度も % も無い: Series3 から
        { [SensorKind.Clock, SensorKind.Power], [2, 3] },
        // 制御・レベルも % なので使用率の線
        { [SensorKind.Control], [1] },
        // 8 本ちょうど(温度・% 無し): 足りない分は空いている 0 と 1 を使う
        { [SensorKind.Clock, SensorKind.Clock, SensorKind.Clock, SensorKind.Clock, SensorKind.Clock, SensorKind.Clock, SensorKind.Clock, SensorKind.Clock], [2, 3, 4, 5, 6, 7, 0, 1] },
    };

    [Theory]
    [MemberData(nameof(SlotCases))]
    public void SeriesStyleSlots_Kinds_TempAndLoadByKind(SensorKind[] kinds, int[] expected)
    {
        Assert.Equal(expected, SeriesStyle.Slots(kinds));
    }

    [Theory]
    [InlineData(0, "Brush.Temp", false)]
    [InlineData(1, "Brush.Load", true)]
    [InlineData(2, "Brush.Series3", false)]
    [InlineData(7, "Brush.Series8", true)]
    public void SeriesStyle_Slot_BrushAndDash(int slot, string brush, bool dashed)
    {
        Assert.Equal(brush, SeriesStyle.BrushKey(slot));
        Assert.Equal(dashed, SeriesStyle.Dash(slot) is not null);
    }

    [Theory]
    [InlineData(SensorKind.Load, true)]
    [InlineData(SensorKind.Level, true)]
    [InlineData(SensorKind.Control, true)]
    [InlineData(SensorKind.Temperature, false)]
    public void SeriesStyleFixedRange_PercentKinds_ZeroToHundred(SensorKind kind, bool fixedRange)
    {
        (double, double)? expected = fixedRange ? (0.0, 100.0) : null;
        Assert.Equal(expected, SeriesStyle.FixedRange(kind));
    }

    [Theory]
    [InlineData(7, "USB")]
    [InlineData(11, "SATA")]
    [InlineData(17, "NVMe")]
    [InlineData(16, "その他(16)")]
    [InlineData(18, "その他(18)")]
    public void SpecTextBusType_Values_Mapped(int value, string expected) => Assert.Equal(expected, SpecText.BusType(value));

    [Theory]
    [InlineData(3, "HDD")]
    [InlineData(4, "SSD")]
    [InlineData(0, "不明(0)")]
    [InlineData(5, "不明(5)")]
    public void SpecTextMediaType_Values_Mapped(int value, string expected) => Assert.Equal(expected, SpecText.MediaType(value));

    private static StaticInfo Info(IReadOnlyDictionary<string, string>? errors = null) => new(
        [new CpuSpec("Example CPU", 8, 16, 3600, 4096, null)],
        [],
        new BoardSpec("Example Inc.", null, "1.0"),
        null,
        [],
        [new DiskSpec("Example SSD", 1_000_204_886_016, 17, "FW1", 4)],
        new OsSpec("Windows", "10.0", "26200"),
        errors ?? new Dictionary<string, string>());

    [Fact]
    public void SpecTextFor_NullItem_ShowsNotAvailable()
    {
        var lines = SpecText.For(DeviceKind.Cpu, Info(), loaded: true);
        Assert.Equal("4 MB", lines.Single(l => l.Label == "L2 キャッシュ").Value);
        Assert.Equal("取得できません", lines.Single(l => l.Label == "L3 キャッシュ").Value);
        Assert.Equal("3600 MHz", lines.Single(l => l.Label == "最大クロック").Value);
    }

    [Fact]
    public void SpecTextFor_WmiFailed_ShowsReason()
    {
        var lines = SpecText.For(DeviceKind.Gpu, Info(new Dictionary<string, string> { ["Gpu"] = "アクセスが拒否されました" }), loaded: true, vramTotalMb: 8192);
        Assert.Equal("取得できません(アクセスが拒否されました)", lines.Single(l => l.Label == "名前").Value);
        Assert.Equal("8192 MB", lines.Single(l => l.Label == "VRAM の総量").Value);
    }

    [Fact]
    public void SpecTextFor_NotLoaded_ShowsDash()
    {
        var lines = SpecText.For(DeviceKind.Motherboard, StaticInfo.Empty, loaded: false);
        Assert.All(lines, l => Assert.Equal("—", l.Value));
    }

    [Fact]
    public void SpecTextFor_Storage_ReadsBusAndMedia()
    {
        var lines = SpecText.For(DeviceKind.Storage, Info(), loaded: true);
        Assert.Equal("NVMe", lines.Single(l => l.Label == "接続").Value);
        Assert.Equal("SSD", lines.Single(l => l.Label == "媒体の種類").Value);
        Assert.Equal("1.00 TB", lines.Single(l => l.Label == "容量").Value);
    }

    [Fact]
    public void SpecTextCopyText_AllSections_CrlfAndPawnIo()
    {
        var text = SpecText.CopyText(Info(), new PawnIoState(false, null), loaded: true, vramTotalMb: null);
        foreach (var section in new[] { "[CPU]", "[GPU]", "[マザーボード]", "[メモリ]", "[ストレージ]", "[全体]" })
        {
            Assert.Contains(section, text, StringComparison.Ordinal);
        }
        Assert.Contains("PawnIO: 入っていません", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", text.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }
}
