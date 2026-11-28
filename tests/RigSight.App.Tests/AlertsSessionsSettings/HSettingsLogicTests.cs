// 担当 H の画面のロジック: ホットキーの文字列(9.9)、数の読み取りと書き方、診断の割合の切り捨て・結論の文、センサー選択の候補。
using System.Windows.Input;
using RigSight.App.Pages.Sessions;
using RigSight.App.Pages.Settings;
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Sessions;

namespace RigSight.App.Tests.AlertsSessionsSettings;

public sealed class HSettingsLogicTests
{
    [Theory]
    [InlineData(ModifierKeys.Control | ModifierKeys.Alt, Key.O, "Ctrl+Alt+O")]
    [InlineData(ModifierKeys.Alt | ModifierKeys.Control, Key.D5, "Ctrl+Alt+5")]
    [InlineData(ModifierKeys.Control | ModifierKeys.Shift, Key.F24, "Ctrl+Shift+F24")]
    [InlineData(ModifierKeys.Windows | ModifierKeys.Shift | ModifierKeys.Alt | ModifierKeys.Control, Key.Z, "Ctrl+Alt+Shift+Win+Z")]
    [InlineData(ModifierKeys.Windows, Key.F1, "Win+F1")]
    [InlineData(ModifierKeys.Control, Key.D0, "Ctrl+0")]
    [InlineData(ModifierKeys.Control, Key.D9, "Ctrl+9")]
    public void HotkeyFormat_AllowedCombination_ReturnsText(ModifierKeys modifiers, Key key, string expected) =>
        Assert.Equal(expected, HotkeyText.Format(modifiers, key));

    [Theory]
    [InlineData(ModifierKeys.None, Key.A)]                         // 修飾キーなし
    [InlineData(ModifierKeys.Shift, Key.A)]                        // Shift だけは文字の入力
    [InlineData(ModifierKeys.Control, Key.Space)]                  // 表に無いキー
    [InlineData(ModifierKeys.Control, Key.NumPad1)]
    [InlineData(ModifierKeys.Control, Key.LeftCtrl)]               // 修飾キーだけ
    [InlineData(ModifierKeys.Control | ModifierKeys.Alt, Key.Tab)]
    public void HotkeyFormat_NotAllowed_ReturnsNull(ModifierKeys modifiers, Key key) =>
        Assert.Null(HotkeyText.Format(modifiers, key));

    [Theory]
    [InlineData(" 90 ", true, 90)]
    [InlineData("85.5", true, 85.5)]
    [InlineData("-5", true, -5)]
    [InlineData("1e3", true, 1000)]
    [InlineData("85,5", false, 0)]   // 小数点はピリオドだけ(E-29)
    [InlineData("", false, 0)]
    [InlineData("NaN", false, 0)]
    [InlineData("abc", false, 0)]
    public void TryNumber_Text_ParsesInvariant(string text, bool ok, double expected)
    {
        Assert.Equal(ok, Ui.TryNumber(text, out var v));
        if (ok)
        {
            Assert.Equal(expected, v);
        }
    }

    [Theory]
    [InlineData(90.0, "90")]
    [InlineData(85.5, "85.5")]
    [InlineData(80.75, "80.75")]
    [InlineData(0.01, "0.01")]
    public void Plain_Number_DropsTrailingZeros(double value, string expected) => Assert.Equal(expected, Ui.Plain(value));

    [Fact]
    public void Plain_Null_IsEmpty() => Assert.Equal("", Ui.Plain(null));

    [Theory]
    [InlineData(3599, "0:59:59")]
    [InlineData(3600, "1:00:00")]
    [InlineData(43200, "12:00:00")]
    [InlineData(0, "0:00:00")]
    public void Duration_Seconds_IsHMmSs(int seconds, string expected) => Assert.Equal(expected, Ui.Duration(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(59, 100, "59.0")]    // 基準の 1 つ手前
    [InlineData(599, 1000, "59.9")]  // 59.9 を 60.0 に丸めない
    [InlineData(60, 100, "60.0")]    // ちょうど
    [InlineData(1, 3, "33.3")]
    public void Percent_Ratio_FloorsToOneDecimal(long hits, long total, string expected) =>
        Assert.Equal(expected, SessionText.Percent(new DiagCount(hits, total).Percent));

    [Fact]
    public void Percent_NoSamples_IsDash() => Assert.Equal("—", SessionText.Percent(DiagCount.Zero.Percent));

    [Fact]
    public void Conclusion_TooShort_UsesCoreText() =>
        Assert.Equal(Diagnosis.TooShortText, SessionText.Conclusion(Diagnosis.Evaluate(DiagCounts.Empty with { Samples = 59 })));

    [Fact]
    public void Conclusion_NoHit_UsesCoreText()
    {
        var c = new DiagCount(0, 100);
        var counts = new DiagCounts(100, c, c, c, c, c, c, c, c);
        Assert.Equal(Diagnosis.NoFindingText, SessionText.Conclusion(Diagnosis.Evaluate(counts)));
    }

    [Fact]
    public void Conclusion_Hits_JoinsCoreConclusions()
    {
        var all = new DiagCount(100, 100);
        var none = new DiagCount(0, 100);
        // GPU が上限 と 熱
        var counts = new DiagCounts(100, all, none, none, all, none, none, all, none);
        Assert.Equal("GPU が上限・熱", SessionText.Conclusion(Diagnosis.Evaluate(counts)));
    }

    [Theory]
    [InlineData(SessionEndReason.Manual, "手動")]
    [InlineData(SessionEndReason.AutoEnd, "自動")]
    [InlineData(SessionEndReason.Timeout, "12 時間")]
    [InlineData(SessionEndReason.AppExit, "アプリの終了")]
    public void EndReason_Value_IsDesignText(SessionEndReason reason, string expected) => Assert.Equal(expected, SessionText.EndReason(reason));

    [Fact]
    public void SensorChoices_MissingRef_ComesFirstMarkedMissing()
    {
        var cpu = new SensorInfo(new SensorKey("/intelcpu/0/temperature/0"), DeviceKind.Cpu, "CPU", "/intelcpu/0", SensorKind.Temperature, "CPU Package", 0);
        var catalog = new SensorCatalog([cpu], new Dictionary<string, string>(), new Dictionary<string, string>());

        var choices = SensorChoice.Build(catalog, "/gone/0/temperature/0");

        Assert.Equal("/gone/0/temperature/0", choices[0].Ref);
        Assert.Equal(SensorChoice.MissingText, choices[0].Detail);
        Assert.Contains(choices, c => c.Ref == RoleIds.CpuTemperature && c.Kind == SensorKind.Temperature);
        Assert.Contains(choices, c => c.Ref == cpu.Key.Identifier && c.Title == "CPU Package");
        Assert.DoesNotContain(choices, c => c.Ref == RoleIds.StorageDrives); // 一覧の役割は選べない
    }

    [Fact]
    public void SensorChoices_KnownRef_NotDuplicated()
    {
        var catalog = new SensorCatalog([], new Dictionary<string, string>(), new Dictionary<string, string>());
        var choices = SensorChoice.Build(catalog, RoleIds.GpuTemperature);
        Assert.Single(choices, c => c.Ref == RoleIds.GpuTemperature);
    }
}
