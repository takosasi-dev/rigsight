// 見出しの字間の分け方(SpacedText)と、代表センサーを選ぶメニューの項目(RepresentativeMenu)の試験。
using RigSight.App.Controls;
using RigSight.App.Pages.Dashboard;
using RigSight.Core.Catalog;
using RigSight.Core.Model;

namespace RigSight.App.Tests.Dashboard;

public sealed class SpacedHeadingTests
{
    [Fact]
    public void Plan_英字と次の英字の間だけ字間を足す_最後の文字と日本語の前後には足さない()
    {
        var plan = SpacedText.Plan("GPU だけ");

        Assert.Equal(["G", "P", "U", " ", "だ", "け"], plan.Select(p => p.Element));
        Assert.Equal([true, true, true, false, false, false], plan.Select(p => p.SpaceAfter));
    }

    [Fact]
    public void Plan_日本語だけ_字間を足さない() =>
        Assert.All(SpacedText.Plan("マザーボード"), p => Assert.False(p.SpaceAfter));

    [Fact]
    public void Plan_絵文字のような2つの文字単位は分けない()
    {
        var plan = SpacedText.Plan("A\U0001F600B");

        Assert.Equal(["A", "\U0001F600", "B"], plan.Select(p => p.Element));
        Assert.Equal([false, false, false], plan.Select(p => p.SpaceAfter));
    }

    // 字の位置 0・10・20(幅 10)、「…」の幅 10。残した最後の字の「終わり」+「…」が最大の幅に入る所まで残す
    [Theory]
    [InlineData(40, 3)] // 30 + 10 = 40: ちょうど入る
    [InlineData(39, 2)] // 1 つ手前: 3 字目を落とす
    [InlineData(25, 1)] // 2 字目の始まり(10)+「…」は入るが、終わり(20)+「…」= 30 は越える
    [InlineData(5, 0)]  // 「…」だけ
    public void KeepBeforeEllipsis_最大の幅_最後の字の終わりで判定する(double maxWidth, int expected) =>
        Assert.Equal(expected, SpacedText.KeepBeforeEllipsis([(0, 10), (10, 10), (20, 10)], 10, maxWidth));

    // ---- 代表センサーを選ぶメニュー ----

    [Theory]
    [InlineData(true, 0)]  // 保存できた: 戻さない
    [InlineData(false, 1)] // 保存に失敗: メモリの設定をファイルの中身に戻す(構成図の「未設定」から選んだ時に戻していなかった)
    public void Choose_保存の成否_失敗した時だけ戻す(bool saved, int expectedReverts)
    {
        var reverts = 0;

        var result = RepresentativeMenu.Choose(() => saved, () => reverts++);

        Assert.Equal(saved, result);
        Assert.Equal(expectedReverts, reverts);
    }

    private static SensorInfo S(string hwId, string hwName, SensorKind kind, string name, int index) =>
        new(new SensorKey($"{hwId}/{kind.ToString().ToLowerInvariant()}/{index}"), DeviceKind.Motherboard, hwName, hwId, kind, name, index);

    private static readonly SensorInfo T1 = S("/lpc/nct0000", "Board", SensorKind.Temperature, "Temperature #1", 1);
    private static readonly SensorInfo T2 = S("/lpc/nct0000", "Board", SensorKind.Temperature, "Temperature #2", 2);
    private static readonly RoleDefinition BoardTemp = Roles.Find(RoleIds.MotherboardTemperature)!;

    [Fact]
    public void Entries_手で選んでいる_その行に印_自動に戻すが押せる()
    {
        var manual = new Dictionary<string, string> { [RoleIds.MotherboardTemperature] = T2.Key.Identifier };
        var catalog = new SensorCatalog([T1, T2], new Dictionary<string, string> { [T1.Key.Identifier] = "ケース" }, manual);

        var entries = RepresentativeMenu.Entries(catalog, manual, BoardTemp);

        Assert.Equal(["ケース", "Temperature #2", RepresentativeMenu.BackToAuto], entries.Select(e => e.Header));
        Assert.Equal([false, true, false], entries.Select(e => e.Checked));
        Assert.True(entries[^1].Enabled);
        Assert.Null(entries[^1].Key);
    }

    [Fact]
    public void Entries_自動のまま_自動に戻すは押せない()
    {
        var manual = new Dictionary<string, string>();
        var catalog = new SensorCatalog([T1, T2], new Dictionary<string, string>(), manual);

        var entries = RepresentativeMenu.Entries(catalog, manual, BoardTemp);

        Assert.False(entries[^1].Enabled);
        Assert.All(entries, e => Assert.False(e.Checked));
    }

    [Fact]
    public void Entries_台が2つ以上_名前にハードウェアの名前を添える()
    {
        var other = S("/lpc/it8000", "Other", SensorKind.Temperature, "Temperature #1", 1);
        var manual = new Dictionary<string, string>();
        var catalog = new SensorCatalog([T1, other], new Dictionary<string, string>(), manual);

        var entries = RepresentativeMenu.Entries(catalog, manual, BoardTemp);

        Assert.Equal(["Temperature #1(Board)", "Temperature #1(Other)", RepresentativeMenu.BackToAuto], entries.Select(e => e.Header));
    }

    [Fact]
    public void Entries_候補が無い_空()
    {
        var manual = new Dictionary<string, string>();
        var catalog = new SensorCatalog([], new Dictionary<string, string>(), manual);

        Assert.Empty(RepresentativeMenu.Entries(catalog, manual, BoardTemp));
    }
}
