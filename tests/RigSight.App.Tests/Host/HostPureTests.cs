// 担当 J の純粋な関数(トレイの数字・ツールチップ・ホットキーの文字列・最後の入力の計算・自動起動の XML と Query の読み取り)の試験。
using RigSight.App.Host;
using RigSight.App.Native;
using RigSight.App.Tray;

namespace RigSight.App.Tests;

public sealed class HostPureTests
{
    [Theory]
    [InlineData(null, "--")]
    [InlineData(double.NaN, "--")]
    [InlineData(double.PositiveInfinity, "--")]
    [InlineData(-0.6, "--")]
    [InlineData(-0.4, "0")]
    [InlineData(0.0, "0")]
    [InlineData(64.4, "64")]
    [InlineData(64.5, "65")]
    [InlineData(999.4, "999")]
    [InlineData(999.5, "--")]
    [InlineData(1000.0, "--")]
    public void TrayIconText_Compose_Value_RoundsOrDashes(double? value, string expected) =>
        Assert.Equal(expected, TrayIconText.Compose(value));

    [Theory]
    [InlineData(1, 16)]
    [InlineData(16, 16)]
    [InlineData(17, 20)]
    [InlineData(20, 20)]
    [InlineData(21, 24)]
    [InlineData(24, 24)]
    [InlineData(25, 32)]
    [InlineData(32, 32)]
    [InlineData(48, 32)]
    public void TrayIconText_IconPx_SystemSize_SnapsUp(int system, int expected) =>
        Assert.Equal(expected, TrayIconText.IconPx(system));

    [Fact]
    public void TrayIconText_FontPx_ThreeDigits_IsSmaller()
    {
        Assert.Equal(TrayIconText.FontPx(16, "99"), TrayIconText.FontPx(16, "--"));
        Assert.True(TrayIconText.FontPx(16, "100") < TrayIconText.FontPx(16, "99"));
        Assert.Equal(4.0, TrayIconText.RadiusPx(16));
        Assert.Equal(8.0, TrayIconText.RadiusPx(32));
    }

    [Fact]
    public void TooltipText_Compose_LongText_CutTo127()
    {
        var shortText = TooltipText.Compose([("CPU 温度", "65.2 °C"), ("CPU 使用率", "12.0 %")]);
        Assert.Equal("CPU 温度 65.2 °C\nCPU 使用率 12.0 %", shortText);
        var exact = TooltipText.Compose([("a", new string('x', 125))]);
        Assert.Equal(127, exact.Length);
        var longText = TooltipText.Compose([("a", new string('x', 126))]);
        Assert.Equal(127, longText.Length);
    }

    [Theory]
    [InlineData("Ctrl+Alt+O", 0x3u, 0x4Fu)]
    [InlineData("ctrl + alt + o", 0x3u, 0x4Fu)]
    [InlineData("Ctrl+Shift+5", 0x6u, 0x35u)]
    [InlineData("Win+F12", 0x8u, 0x7Bu)]
    [InlineData("Alt+Space", 0x1u, 0x20u)]
    public void HotkeyCombo_TryParse_Valid_ReturnsModsAndKey(string combo, uint mods, uint vk)
    {
        Assert.True(HotkeyCombo.TryParse(combo, out var m, out var v));
        Assert.Equal(mods, m);
        Assert.Equal(vk, v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("O")]
    [InlineData("F5")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Ctrl+O")]
    [InlineData("Hyper+O")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+LeftShift")]
    [InlineData("Ctrl+65")]
    [InlineData("Ctrl+NoSuchKey")]
    public void HotkeyCombo_TryParse_Invalid_ReturnsFalse(string combo) =>
        Assert.False(HotkeyCombo.TryParse(combo, out _, out _));

    [Theory]
    [InlineData(10_000L, 9_000u, 1_000)]
    [InlineData(10_000L, 10_000u, 0)]
    [InlineData(10_000L, 10_001u, 0)]                     // 読む間の競り合いで最後の入力が先に見えた
    [InlineData(0x1_0000_0010L, 0xFFFF_FFF0u, 0x20)]       // 32 ビットの折り返しをまたぐ
    [InlineData(0x5_0000_0000L + 500, 100u, 400)]          // 何周目でも下位 32 ビットで比べる
    public void InputNative_IdleFor_Ticks_DiffIn32Bits(long now, uint last, int expectedMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), InputNative.IdleFor(now, last));

    [Fact]
    public void AutoStartTask_BuildXml_Table910_RoundTrips()
    {
        const string exe = @"D:\アプリ & ツール\RigSight\RigSight.exe";
        var xml = AutoStartTask.BuildXml(exe, "S-1-5-21-1-2-3-1001");
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-16\"?>", xml, StringComparison.Ordinal);
        foreach (var part in new[]
        {
            "<LogonTrigger>", "<UserId>S-1-5-21-1-2-3-1001</UserId>", "<LogonType>InteractiveToken</LogonType>",
            "<RunLevel>HighestAvailable</RunLevel>", "<MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>",
            "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>", "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>",
            "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", "<Arguments>--tray</Arguments>", "&amp;",
        })
        {
            Assert.Contains(part, xml, StringComparison.Ordinal);
        }
        Assert.Equal(exe, AutoStartTask.ReadCommand(xml));
    }

    [Theory]
    [InlineData("<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Actions><Exec><Command>C:\\A\\RigSight.exe</Command></Exec></Actions></Task>", "C:\\A\\RigSight.exe")]
    [InlineData("<Task><Actions><Exec><Command>  \"C:\\A B\\RigSight.exe\" </Command></Exec></Actions></Task>", "C:\\A B\\RigSight.exe")]
    [InlineData("<Task><Actions><Exec><Command></Command></Exec></Actions></Task>", null)]
    [InlineData("<Task><Actions /></Task>", null)]
    [InlineData("エラー: 指定されたファイルが見つかりません。", null)]
    [InlineData("", null)]
    public void AutoStartTask_ReadCommand_QueryOutput_ReadsPath(string output, string? expected) =>
        Assert.Equal(expected, AutoStartTask.ReadCommand(output));

    [Theory]
    [InlineData(@"C:\A\RigSight.exe", @"c:\a\rigsight.EXE", true)]
    [InlineData(@"C:\A\..\A\RigSight.exe", @"C:\A\RigSight.exe", true)]
    [InlineData(@"C:\A\RigSight.exe", @"C:\B\RigSight.exe", false)]
    public void AutoStartTask_SamePath_Paths_ComparesIgnoringCase(string a, string b, bool expected) =>
        Assert.Equal(expected, AutoStartTask.SamePath(a, b));
}
