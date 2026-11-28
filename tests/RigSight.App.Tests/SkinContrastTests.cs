// スキンの表の色のコントラスト比を確かめる(画面設計書 AC-G4)。押された切り替えボタンの文字の読みやすさも見る。
using RigSight.App.Themes;

namespace RigSight.App.Tests;

public sealed class SkinContrastTests
{
    public static TheoryData<int> Rows()
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < SkinPalettes.All.Count; i++)
        {
            data.Add(i);
        }
        return data;
    }

    private static double Ratio(string fg, string bg) => SkinManager.Contrast(SkinManager.Parse(fg), SkinManager.Parse(bg));

    private static string Name(SkinPalette p) => $"{p.Id}-{p.Mode}";

    [Theory]
    [MemberData(nameof(Rows))]
    public void SkinPalette_TextAndSubOnSurface_AtLeast4_5(int row)
    {
        var p = SkinPalettes.All[row];
        Assert.True(Ratio(p.Text, p.Surface) >= 4.5, $"{Name(p)} Text {Ratio(p.Text, p.Surface):0.00}");
        Assert.True(Ratio(p.Sub, p.Surface) >= 4.5, $"{Name(p)} Sub {Ratio(p.Sub, p.Surface):0.00}");
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void SkinPalette_TempAndLoadOnSurface_AtLeast3(int row)
    {
        var p = SkinPalettes.All[row];
        Assert.True(Ratio(p.Temp, p.Surface) >= 3, $"{Name(p)} Temp {Ratio(p.Temp, p.Surface):0.00}");
        Assert.True(Ratio(p.Load, p.Surface) >= 3, $"{Name(p)} Load {Ratio(p.Load, p.Surface):0.00}");
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void SkinPalette_ChipOnTextOnChipOn_AtLeast4_5(int row)
    {
        var p = SkinPalettes.All[row];
        var text = p.ChipOnTextOverride ?? SkinManager.ReadableOn(p.ChipOn);
        Assert.True(Ratio(text, p.ChipOn) >= 4.5, $"{Name(p)} ChipOnText {Ratio(text, p.ChipOn):0.00}");
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void SkinPalette_AccentTextOnAccent_AtLeast4_5(int row)
    {
        var p = SkinPalettes.All[row];
        var text = SkinManager.ReadableOn(p.Accent);
        Assert.True(Ratio(text, p.Accent) >= 4.5, $"{Name(p)} AccentText {Ratio(text, p.Accent):0.00}");
    }

    [Theory]
    [InlineData("#FFFFFF", "#FFFFFF", 1.0)]
    [InlineData("#FFFFFF", "#000000", 21.0)]
    [InlineData("#767676", "#FFFFFF", 4.54)]
    public void Contrast_KnownPairs_MatchesWcag(string fg, string bg, double expected)
    {
        Assert.Equal(expected, Ratio(fg, bg), 2);
    }
}
