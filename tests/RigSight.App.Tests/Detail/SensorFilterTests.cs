// 詳細の表の「名前で探す」の試験: 表示名と LHM の名前の両方で探す・大文字小文字を区別しない・見出しは下に行が残る物だけ・件数の文字。
using RigSight.App.Pages.Detail;
using RigSight.Core.Model;

namespace RigSight.App.Tests.Detail;

public sealed class SensorFilterTests
{
    private static SensorRow Row(string hw, SensorKind kind, string lhm, int index, string? alias = null) =>
        new(new SensorInfo(new SensorKey($"{hw}/{kind.ToString().ToLowerInvariant()}/{index}"), DeviceKind.Memory, hw, hw, kind, lhm, index), alias ?? lhm, hidden: false);

    // メモリの実機の形: ハードウェアが2つ(/vram が先)で、どちらにも同じ名前のセンサーがある
    private static readonly GroupRow Vram = new("Virtual Memory", 0);
    private static readonly GroupRow Ram = new("Total Memory", 0);
    private static readonly GroupRow Data = new("データ量", 1);
    private static readonly GroupRow Load = new("使用率", 1);
    private static readonly SensorRow VramUsed = Row("/vram", SensorKind.Data, "Memory Used", 0);
    private static readonly SensorRow VramLoad = Row("/vram", SensorKind.Load, "Memory", 0);
    private static readonly SensorRow RamUsed = Row("/ram", SensorKind.Data, "Memory Used", 1, alias: "使っている量");
    private static readonly SensorRow RamFree = Row("/ram", SensorKind.Data, "Memory Available", 2);
    private static readonly SensorRow RamLoad = Row("/ram", SensorKind.Load, "Memory", 1);

    private static readonly IReadOnlyList<object> Table =
        [Vram, Data, VramUsed, Load, VramLoad, Ram, Data, RamUsed, RamFree, Load, RamLoad];

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Apply_空の文字_元の並びのまま(string? query) =>
        Assert.Equal(Table, SensorFilter.Apply(Table, query));

    [Fact]
    public void Apply_大文字小文字を区別しない_見出しは行が残る物だけ()
    {
        var shown = SensorFilter.Apply(Table, "AVAILABLE");

        Assert.Equal([Ram, Data, RamFree], shown);
    }

    [Fact]
    public void Apply_別名の行も_LHM_の名前で見つかる()
    {
        var shown = SensorFilter.Apply(Table, "memory used");

        Assert.Equal([Vram, Data, VramUsed, Ram, Data, RamUsed], shown);
    }

    [Fact]
    public void Apply_別名で探すと_その行だけ()
    {
        var shown = SensorFilter.Apply(Table, "使っている");

        Assert.Equal([Ram, Data, RamUsed], shown);
    }

    [Fact]
    public void Apply_前後の空白は無視する()
    {
        Assert.Equal(SensorFilter.Apply(Table, "available"), SensorFilter.Apply(Table, "  available "));
    }

    [Fact]
    public void Apply_合う行が無い_見出しも出さない()
    {
        Assert.Empty(SensorFilter.Apply(Table, "fan"));
    }

    [Fact]
    public void Apply_ハードウェアの見出しが無い表_種類の見出しだけで絞る()
    {
        IReadOnlyList<object> single = [Data, RamUsed, RamFree, Load, RamLoad];

        Assert.Equal([Data, RamFree], SensorFilter.Apply(single, "available"));
        Assert.Equal([Data, RamUsed, RamFree, Load, RamLoad], SensorFilter.Apply(single, "mem"));
    }

    [Theory]
    [InlineData(0, 39, "", "39 件")]
    [InlineData(4, 39, "core #1", "4 / 39 件")]
    [InlineData(0, 39, "fan", "0 / 39 件")]
    [InlineData(39, 39, " ", "39 件")]
    public void CountText_絞っているときだけ_出した数と全部の数(int shown, int total, string query, string expected) =>
        Assert.Equal(expected, SensorFilter.CountText(shown, total, query));

    [Fact]
    public void CountRows_見出しは数えない() =>
        Assert.Equal(5, SensorFilter.CountRows(Table));
}
