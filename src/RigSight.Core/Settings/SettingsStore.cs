// settings.json の読み書き(FR-46・FR-47)。壊れ・形の違い・知らない schemaVersion は改名して既定で始める。
// 読めた後は SettingsValidator で範囲の中に直し、初回は例のルールを足す。直した・足したときは書き戻す。
using System.Text.Json;
using System.Text.Json.Serialization;
using RigSight.Core.Infra;
using RigSight.Core.Model;
using Serilog;

namespace RigSight.Core.Settings;

public sealed class SettingsStore
{
    /// <summary>JsonFile.Options と同じ書き出しの形で、列挙だけ寛容に読む。</summary>
    public static JsonSerializerOptions JsonOptions { get; } = CreateOptions();

    private readonly AppPaths _paths;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly Action<string, string>? _writeText;

    /// <param name="writeText">一時ファイルへの書き込み(パス, 中身)を差し替える口。テストで失敗させるのに使う。</param>
    public SettingsStore(AppPaths paths, IClock clock, ILogger log, Action<string, string>? writeText = null)
    {
        _paths = paths;
        _clock = clock;
        _log = log;
        _writeText = writeText;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var o = new JsonSerializerOptions(JsonFile.Options);
        for (var i = o.Converters.Count - 1; i >= 0; i--)
        {
            if (o.Converters[i] is JsonStringEnumConverter)
            {
                o.Converters.RemoveAt(i);
            }
        }
        o.Converters.Insert(0, new LenientEnumConverterFactory());
        return o;
    }

    public LoadResult<AppSettings> Load()
    {
        var path = _paths.SettingsFile;
        var existed = File.Exists(path);
        int? unknownVersion = null;
        var r = JsonFile.Load(path, _clock, () => new AppSettings(), s =>
        {
            if (s.SchemaVersion == AppSettings.CurrentSchemaVersion)
            {
                return true;
            }
            unknownVersion = s.SchemaVersion;
            return false;
        }, JsonOptions);

        var warnings = new List<string>();
        if (unknownVersion is not null && r.BrokenRenamedTo is not null)
        {
            warnings.Add($"settings.json の schemaVersion {unknownVersion} はこの版では読めません");
        }
        else
        {
            warnings.AddRange(r.Warnings);
        }
        if (r.BrokenRenamedTo is not null)
        {
            warnings.Add($"{Path.GetFileName(r.BrokenRenamedTo)} に改名し、既定の設定で始めました");
        }

        var settings = r.Value;
        var fixes = SettingsValidator.Normalize(settings);
        warnings.AddRange(fixes);
        var addedExamples = false;
        if (!settings.Flags.ExampleRulesCreated)
        {
            foreach (var rule in SettingsDefaults.ExampleRules())
            {
                if (SettingsValidator.CanAddRule(settings.Alerts.Count))
                {
                    settings.Alerts.Add(rule);
                }
            }
            settings.Flags.ExampleRulesCreated = true;
            addedExamples = true;
        }

        foreach (var w in warnings)
        {
            _log.Warning("設定: {Warning}", w);
        }
        if (!existed || r.BrokenRenamedTo is not null || fixes.Count > 0 || addedExamples)
        {
            TrySave(settings);
        }
        return new LoadResult<AppSettings>(settings, r.BrokenRenamedTo, warnings);
    }

    /// <summary>一時ファイルに書いてから置き換える。失敗したら例外を投げ、元のファイルは変わらない。</summary>
    public void Save(AppSettings settings) => JsonFile.SaveAtomic(_paths.SettingsFile, settings, JsonOptions, _writeText);

    private void TrySave(AppSettings settings)
    {
        try
        {
            Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "settings.json を書けませんでした");
        }
    }
}
