// ログの試験の偽物: ISensorDirectory、ログを溜める Serilog の受け口、書き込み中のファイルを読む補助。
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using Serilog.Core;
using Serilog.Events;

namespace RigSight.Core.Tests.Log;

internal sealed class FakeDirectory(IReadOnlyList<SensorInfo> sensors) : ISensorDirectory
{
    public Dictionary<SensorKey, string> Aliases { get; } = [];
    public Dictionary<string, SensorKey> Roles { get; } = new(StringComparer.Ordinal);
    public IReadOnlyList<SensorInfo> Sensors => sensors;
    public SensorInfo? Find(SensorKey key) => sensors.FirstOrDefault(s => s.Key == key);
    public string DisplayName(SensorKey key) =>
        Aliases.TryGetValue(key, out var a) ? a : Find(key)?.LhmName ?? key.Identifier;
    public SensorKey? Representative(string roleId) => Roles.TryGetValue(roleId, out var k) ? k : null;
    public SensorKey? Resolve(string valueRef) =>
        RigSight.Core.Catalog.Roles.IsRoleId(valueRef) ? Representative(valueRef)
        : Find(new SensorKey(valueRef)) is not null ? new SensorKey(valueRef) : null;
    public IReadOnlyList<SensorKey> RepresentativeKeys => [.. Roles.Values.Distinct()];

    public static SensorInfo Info(string id, string name, SensorKind kind, DeviceKind device = DeviceKind.Cpu) =>
        new(new SensorKey(id), device, "HW", "/hw/0", kind, name, 0);
}

internal sealed class ListSink : ILogEventSink
{
    public List<LogEvent> Events { get; } = [];
    public void Emit(LogEvent logEvent)
    {
        lock (Events)
        {
            Events.Add(logEvent);
        }
    }
}

internal static class SharedFile
{
    /// <summary>書き手が開いたままのファイルも読めるように、共有で開いて全部を読む。</summary>
    public static byte[] ReadAllBytes(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    public static string ReadAllText(string path) => System.Text.Encoding.UTF8.GetString(ReadAllBytes(path));
}
