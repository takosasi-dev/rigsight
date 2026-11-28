// 担当 P3 の画面のロジック: 発報の履歴の行の文字、セッションの名前の検査(30・31 文字)、プリセットの複製の名前と中身。
using RigSight.App.Pages;
using RigSight.App.Pages.Sessions;
using RigSight.App.Pages.Settings.Overlay;
using RigSight.Core.Records;
using RigSight.Core.Settings;

namespace RigSight.App.Tests.AlertsSessionsSettings;

public sealed class P3LogicTests
{
    [Theory]
    [InlineData(true, Comparison.GreaterOrEqual, "72.0 °C 以上", AlertHistoryRow.Notified)]
    [InlineData(false, Comparison.LessOrEqual, "72.0 °C 以下", AlertHistoryRow.NotNotified)]
    public void AlertHistoryRowFrom_Entry_FormatsColumns(bool notified, Comparison comparison, string condition, string notifiedText)
    {
        var at = new DateTime(2026, 10, 27, 20, 31, 5, DateTimeKind.Local).ToUniversalTime();
        var row = AlertHistoryRow.From(new AlertHistoryEntry(at, Guid.NewGuid(), "/gpu-nvidia/0/temperature/0", "GPU Core", 73.04, "73.0 °C",
            comparison, 72, "72.0 °C", notified));
        Assert.Equal(("2026/10/27 20:31:05", "GPU Core", "73.0 °C", condition, notifiedText),
            (row.At, row.SensorName, row.ValueText, row.Condition, row.NotifiedText));
    }

    [Theory]
    [InlineData("", true, false)]
    [InlineData("   ", true, false)]
    [InlineData("", false, true)]
    [InlineData("   ", false, true)]
    [InlineData("a", false, false)]
    public void SessionNameError_EmptyAllowedOnlyForStart(string text, bool allowEmpty, bool error) =>
        Assert.Equal(error, SessionText.NameError(text, allowEmpty) is not null);

    [Theory]
    [InlineData(30, false)]
    [InlineData(31, true)]
    public void SessionNameError_Length_ThirtyMax(int length, bool error) =>
        Assert.Equal(error, SessionText.NameError(new string('あ', length), allowEmpty: true) is not null);

    [Theory]
    [InlineData("ゲーム", "ゲーム のコピー")]
    [InlineData("123456789012345", "123456789012345 のコピー")]   // 15 文字: そのまま 20 文字
    [InlineData("1234567890123456", "123456789012345 のコピー")]  // 16 文字: 元を切って 20 文字に
    [InlineData("12345678901234567890", "123456789012345 のコピー")]
    [InlineData("12345678901234 6", "12345678901234 のコピー")]   // 切った端の空白は落とす
    public void CopyName_FitsTwentyAndKeepsSuffix(string original, string expected)
    {
        var name = PresetCopy.CopyName(original, []);
        Assert.Equal(expected, name);
        Assert.True(SettingsValidator.IsPresetNameValid(name));
    }

    [Theory]
    [InlineData("ゲーム のコピー", "ゲーム のコピー 2")]
    [InlineData("ゲーム のコピー 2", "ゲーム のコピー 3")]
    [InlineData("のコピー", "のコピー のコピー")]          // 名前そのものが「のコピー」なら元の名前として扱う
    [InlineData("ゲーム のコピー版", "ゲーム のコピー版 のコピー")]
    public void CopyName_OfCopy_CountsUpInsteadOfRepeating(string original, string expected) =>
        Assert.Equal(expected, PresetCopy.CopyName(original, ["ゲーム のコピー", original]));

    [Fact]
    public void CopyName_Taken_AddsNumber()
    {
        Assert.Equal("ゲーム のコピー 2", PresetCopy.CopyName("ゲーム", ["ゲーム", "ゲーム のコピー"]));
        Assert.Equal("1234567890123 のコピー 3", PresetCopy.CopyName("1234567890123456", ["123456789012345 のコピー", "1234567890123 のコピー 2"]));
    }

    [Fact]
    public void Duplicate_DeepCopy_DoesNotShareRows()
    {
        var source = SettingsDefaults.Preset();
        source.Font.Size = 22;
        var copy = PresetCopy.Duplicate(source, [source.Name]);

        Assert.Equal(source.Name + " のコピー", copy.Name);
        Assert.Equal(22, copy.Font.Size);
        Assert.Equal(source.Rows.Count, copy.Rows.Count);
        Assert.Equal(source.Rows[0].Values[0].Ref, copy.Rows[0].Values[0].Ref);
        Assert.NotSame(source.Rows, copy.Rows);
        Assert.NotSame(source.Font, copy.Font);
        copy.Rows[0].Label = "別";
        Assert.NotEqual("別", source.Rows[0].Label);
        Assert.True(SettingsValidator.IsPresetValid(copy));
    }
}
