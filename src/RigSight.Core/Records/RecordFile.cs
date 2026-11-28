// 9.16 の記録のファイルに共通の読み書き。壊れていたら JsonFile.Load の形で改名して空から始め、改名した先を覚える。
// 書き込みの失敗は applog に書いて続ける(取得のスレッドや画面を止めない)。
using RigSight.Core.Infra;
using RigSight.Core.Model;
using Serilog;

namespace RigSight.Core.Records;

internal static class RecordFile
{
    public static List<T> LoadList<T>(string path, IClock clock, ILogger log, List<string> renamed, Func<T, bool>? isValid = null)
    {
        var r = JsonFile.Load<List<T>>(path, clock, () => [], list => list.All(x => x is not null && (isValid is null || isValid(x))));
        Note(r, log, renamed);
        return r.Value;
    }

    public static void Note<T>(LoadResult<T> r, ILogger log, List<string> renamed)
    {
        foreach (var w in r.Warnings)
        {
            log.Warning("記録: {Warning}", w);
        }
        if (r.BrokenRenamedTo is { } to)
        {
            renamed.Add(to);
            log.Warning("壊れた記録のファイルを {Path} に改名し、空から始めました", to);
        }
    }

    public static void TrySave<T>(string path, T value, ILogger log)
    {
        try
        {
            JsonFile.SaveAtomic(path, value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning(ex, "{File} を書けませんでした", Path.GetFileName(path));
        }
    }

    /// <summary>上限を超えた古い物を消し、消したことを applog に書く。list は古い順に並んでいること。</summary>
    public static void TrimOldest<T>(List<T> list, int max, string path, ILogger log)
    {
        if (list.Count <= max)
        {
            return;
        }
        var removed = list.Count - max;
        list.RemoveRange(0, removed);
        log.Information("{File} の上限 {Max} を超えたため古い {Removed} 件を消しました", Path.GetFileName(path), max, removed);
    }
}
