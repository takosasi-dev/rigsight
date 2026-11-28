// データを置く場所を1か所で決める。本番は LOCALAPPDATA の RigSight、テストは一時フォルダを渡す。
namespace RigSight.Core.Infra;

public sealed record AppPaths(string Root)
{
    public static AppPaths Default() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RigSight"));

    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string DefaultLogFolder => Path.Combine(Root, "logs");
    public string AppLogFolder => Path.Combine(Root, "applog");
    public string SessionsFile => Path.Combine(Root, "sessions.json");
    public string MarkersFile => Path.Combine(Root, "markers.json");
    public string EnergyFile => Path.Combine(Root, "energy.json");
    public string SnapshotFile => Path.Combine(Root, "snapshot.json");
    public string ConfigChangesFile => Path.Combine(Root, "config-changes.json");
    public string StorageHistoryFile => Path.Combine(Root, "storage-history.json");
    public string AlertHistoryFile => Path.Combine(Root, "alert-history.json");
    /// <summary>セッションを記録している間だけ置く印(異常終了を次の起動で知るため)。</summary>
    public string ActiveSessionFile => Path.Combine(Root, "session-active.json");

    public string LogFolder(string? configured) => string.IsNullOrWhiteSpace(configured) ? DefaultLogFolder : configured;
}
