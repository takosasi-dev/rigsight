// SettingsStore の読み書き: 初回・壊れたファイル・知らない schemaVersion・寛容な列挙・知らない欄の書き戻し・保存の失敗(FR-46・FR-47、AC-19・AC-43)。
using System.Text;
using System.Text.Json;
using RigSight.Core.Infra;
using RigSight.Core.Settings;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeClock _clock = new();
    private readonly AppPaths _paths;

    public SettingsStoreTests() => _paths = new AppPaths(_dir.Path);

    public void Dispose() => _dir.Dispose();

    private SettingsStore Store(Action<string, string>? write = null) => new(_paths, _clock, Serilog.Core.Logger.None, write);

    private string[] BrokenFiles() => Directory.GetFiles(_dir.Path, "settings.broken-*.json");

    [Fact]
    public void Load_FileMissing_ReturnsDefaultsWithoutWarnings()
    {
        var r = Store().Load();

        Assert.Empty(r.Warnings);
        Assert.Null(r.BrokenRenamedTo);
        Assert.Equal(["cpu", "gpu", "memory", "storage", "motherboard"], r.Value.Dashboard.Cards.Select(c => c.Id));
        Assert.Single(r.Value.Overlay.Presets);
        Assert.Equal(3, r.Value.Alerts.Count);
        Assert.All(r.Value.Alerts, a => Assert.False(a.Enabled));
        Assert.True(r.Value.Flags.ExampleRulesCreated);
        Assert.True(File.Exists(_paths.SettingsFile));
    }

    [Fact]
    public void Load_Twice_ExampleRulesAreNotAddedAgain()
    {
        Store().Load();
        var second = Store().Load();

        Assert.Equal(3, second.Value.Alerts.Count);
        Assert.Empty(second.Warnings);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{ "sampling": { "intervalMs": "abc" } }""")]
    [InlineData("""{ "schemaVersion": 2 }""")]
    [InlineData("""{ "schemaVersion": 0 }""")]
    public void Load_BrokenOrUnknownVersion_RenamesAndReturnsDefaults(string content)
    {
        File.WriteAllText(_paths.SettingsFile, content);

        var r = Store().Load();

        var broken = Assert.Single(BrokenFiles());
        Assert.Equal(broken, r.BrokenRenamedTo);
        Assert.Equal(content, File.ReadAllText(broken));
        Assert.NotEmpty(r.Warnings);
        Assert.Equal(1000, r.Value.Sampling.IntervalMs);
        Assert.Equal(5, r.Value.Dashboard.Cards.Count);
    }

    [Fact]
    public void Load_SchemaVersionOne_IsNotRenamed()
    {
        File.WriteAllText(_paths.SettingsFile, """{ "schemaVersion": 1, "sampling": { "intervalMs": 500 } }""");

        var r = Store().Load();

        Assert.Empty(BrokenFiles());
        Assert.Equal(500, r.Value.Sampling.IntervalMs);
    }

    [Fact]
    public void Load_UnknownEnumNames_FallBackPerFieldWithoutBreakingFile()
    {
        File.WriteAllText(_paths.SettingsFile, """
            {
              "schemaVersion": 1,
              "skin": "Neon",
              "mode": "Purple",
              "log": { "target": 7 },
              "alerts": [ { "sensor": "Cpu.Temperature", "comparison": "Sideways", "threshold": 90, "clear": 85 } ],
              "overlay": { "presets": [ { "name": "A", "layout": "Diagonal", "font": { "outline": "Wavy", "family": null } } ] }
            }
            """);

        var r = Store().Load();

        Assert.Empty(BrokenFiles());
        Assert.Equal(SkinId.Fluent, r.Value.Skin);
        Assert.Equal(SkinMode.Dark, r.Value.Mode);
        Assert.Equal(LogTarget.Representatives, r.Value.Log.Target);
        Assert.Equal(Comparison.GreaterOrEqual, r.Value.Alerts[0].Comparison);
        var preset = r.Value.Overlay.Presets[0];
        Assert.Equal(OverlayLayout.Vertical, preset.Layout);
        Assert.Equal(OverlayOutline.Thin, preset.Font.Outline);
        Assert.Equal(OverlayFontFamily.Skin, preset.Font.Family);
        Assert.Equal(7, r.Warnings.Count);
        // 書き戻したファイルは名前の文字列
        Assert.Contains("\"outline\": \"Thin\"", File.ReadAllText(_paths.SettingsFile), StringComparison.Ordinal);
    }

    [Fact]
    public void Load_UnknownEnumsInCardsAndPresets_FixedAndWrittenAsNames()
    {
        File.WriteAllText(_paths.SettingsFile, """
            {
              "schemaVersion": 1,
              "dashboard": { "cards": [
                { "id": "cpu", "kind": "Cpuu", "form": "Graph", "big": ["Cpu.Load"], "series": ["Cpu.Load"] },
                { "id": "gpu", "kind": "Gpu", "form": "Bars", "big": ["Gpu.Load"] },
                { "id": "custom-1b4e28ba-2fa1-11d2-883f-0016d3cca427", "kind": "Weird", "title": "t", "big": ["Cpu.Load"] }
              ] },
              "overlay": { "presets": [ { "position": "Middle", "font": { "outlineColor": "Pink" }, "smoothing": "Avg9s", "refresh": "Every8" } ] }
            }
            """);

        var r = Store().Load();

        Assert.Empty(BrokenFiles());
        Assert.Equal(["cpu", "gpu", "memory", "storage", "motherboard"], r.Value.Dashboard.Cards.Select(c => c.Id));
        Assert.Equal(CardKind.Cpu, r.Value.Dashboard.Cards[0].Kind);
        Assert.Equal(CardForm.Graph, r.Value.Dashboard.Cards[1].Form);
        var p = r.Value.Overlay.Presets[0];
        Assert.Equal(OverlayPosition.TopLeft, p.Position);
        Assert.Equal(OutlineColor.Black, p.Font.OutlineColor);
        Assert.Equal(OverlaySmoothing.None, p.Smoothing);
        Assert.Equal(OverlayRefresh.EverySample, p.Refresh);
        Assert.DoesNotContain("\"-1\"", File.ReadAllText(_paths.SettingsFile), StringComparison.Ordinal);
    }

    [Fact]
    public void Load_EnumNameDifferentCase_IsAccepted()
    {
        File.WriteAllText(_paths.SettingsFile, """{ "schemaVersion": 1, "skin": "retroterminal" }""");

        Assert.Equal(SkinId.RetroTerminal, Store().Load().Value.Skin);
    }

    [Fact]
    public void Load_NullSections_DoNotCrash()
    {
        File.WriteAllText(_paths.SettingsFile, """
            {
              "schemaVersion": 1, "sampling": null, "window": null, "aliases": { "/a/0/load/0": null }, "representatives": null,
              "log": { "selected": null }, "alerts": null, "tray": null, "mini": { "sensors": [null] },
              "overlay": { "presets": [ null, { "font": null, "background": null, "colors": null, "rows": [ null, { "label": null, "values": null } ] } ] },
              "hotkeys": { "marker": null }, "power": null, "energy": null, "autoSession": null, "idleAlert": null,
              "dashboard": { "cards": [ null, { "id": "cpu", "kind": "Cpu", "big": null, "small": null, "series": null } ] },
              "hiddenSensors": null, "flags": null
            }
            """);

        var r = Store().Load();

        Assert.Empty(BrokenFiles());
        Assert.Equal(1000, r.Value.Sampling.IntervalMs);
        Assert.Empty(r.Value.Aliases);
        Assert.Equal("Ctrl+Alt+K", r.Value.Hotkeys.Marker);
        Assert.Equal(5, r.Value.Dashboard.Cards.Count);
        Assert.Equal(["Cpu.Temperature", "Cpu.Load"], r.Value.Dashboard.Cards[0].Big);
        Assert.Single(r.Value.Overlay.Presets);
        Assert.Empty(r.Value.Overlay.Presets[0].Rows);
        Assert.Equal(3, r.Value.Alerts.Count);
    }

    [Fact]
    public void LoadAndSave_UnknownRootFields_AreWrittenBack()
    {
        File.WriteAllText(_paths.SettingsFile, """{ "schemaVersion": 1, "futureFeature": { "level": 3 }, "futureFlag": true }""");
        var store = Store();

        var r = store.Load();
        r.Value.CloseToTray = false;
        store.Save(r.Value);

        var text = File.ReadAllText(_paths.SettingsFile);
        Assert.Contains("\"futureFeature\"", text, StringComparison.Ordinal);
        Assert.Contains("\"futureFlag\": true", text, StringComparison.Ordinal);
        var again = Store().Load().Value;
        Assert.NotNull(again.Extra);
        Assert.Equal(3, again.Extra["futureFeature"].GetProperty("level").GetInt32());
    }

    [Fact]
    public void Save_WriteFails_OriginalFileUnchangedAndNoTempLeft()
    {
        var store = Store();
        var settings = store.Load().Value;
        store.Save(settings);
        var before = File.ReadAllBytes(_paths.SettingsFile);

        var failing = Store((path, text) =>
        {
            File.WriteAllText(path, text[..10]);
            throw new IOException("ディスクがいっぱいです");
        });
        settings.Sampling.IntervalMs = 250;

        Assert.Throws<IOException>(() => failing.Save(settings));
        Assert.Equal(before, File.ReadAllBytes(_paths.SettingsFile));
        Assert.False(File.Exists(_paths.SettingsFile + ".tmp"));
    }

    [Fact]
    public void Save_Success_NoTempLeftAndUtf8WithoutBomAndLf()
    {
        var store = Store();
        var settings = store.Load().Value;
        settings.Aliases["/intelcpu/0/temperature/0"] = "CPU温度";

        store.Save(settings);

        Assert.Empty(Directory.GetFiles(_dir.Path, "*.tmp"));
        var bytes = File.ReadAllBytes(_paths.SettingsFile);
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain('\r', text);
        Assert.Contains("\"schemaVersion\": 1", text, StringComparison.Ordinal);
        Assert.Contains("\"skin\": \"Fluent\"", text, StringComparison.Ordinal);
        Assert.Contains("CPU温度", text, StringComparison.Ordinal);
    }

    [Fact]
    public void JsonOptions_DefaultSettings_SerializeSameAsJsonFileOptions()
    {
        var settings = new AppSettings();
        settings.Dashboard.Cards = SettingsDefaults.Cards();
        settings.Overlay.Presets = [SettingsDefaults.Preset()];
        settings.Alerts = SettingsDefaults.ExampleRules();

        Assert.Equal(JsonSerializer.Serialize(settings, JsonFile.Options), JsonSerializer.Serialize(settings, SettingsStore.JsonOptions));
    }
}
