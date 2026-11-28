// セッションの一覧の1行と、一覧・診断・比較で共通に使う文字(終わり方・診断の結論・割合)。
// 診断の文は Core(Diagnosis)が返す文字列だけを使い、ここで文を足さない(INV-14)。
using RigSight.App.Pages.Settings;
using RigSight.Core.Format;
using RigSight.Core.Sessions;

namespace RigSight.App.Pages.Sessions;

public sealed record SessionRow(Guid Id, string Name, string Start, string Length, string EndReason, string Conclusion)
{
    public string AutomationId => "Session.Row." + Id.ToString("N");
    public string DeleteName => $"セッション「{Name}」を消す";

    public static SessionRow From(SessionRecord r) => new(
        r.Id, r.Name, Ui.LocalDateTime(r.StartedAtUtc), Ui.Duration(r.EndedAtUtc - r.StartedAtUtc),
        SessionText.EndReason(r.EndReason), SessionText.Conclusion(Diagnosis.Evaluate(r.DiagCounts)));
}

public static class SessionText
{
    /// <summary>「FPS の対象: ExampleGame.exe」。測っていなければ null。診断の欄に出すので数値は書かない(INV-14。値は比較の表に出る)。</summary>
    public static string? Fps(SessionRecord r) => r.FpsProcess is { } p ? "FPS の対象: " + p : null;

    public static string EndReason(SessionEndReason reason) => reason switch
    {
        SessionEndReason.Manual => "手動",
        SessionEndReason.AutoEnd => "自動",
        SessionEndReason.Timeout => "12 時間",
        _ => "アプリの終了",
    };

    /// <summary>一覧と比較に出す結論: 当たった判定の結論を並べる。短すぎ・全部外れは Core の文。</summary>
    public static string Conclusion(DiagnosisResult result) =>
        result.TooShort ? Diagnosis.TooShortText
        : result.Hits.Count == 0 ? Diagnosis.NoFindingText
        : string.Join("・", result.Hits.Select(h => h.Conclusion));

    /// <summary>名前の入力の検査。allowEmpty なら空白だけ(既定の名前で始める)も許す。正しくなければ赤字の文、正しければ null。</summary>
    public static string? NameError(string text, bool allowEmpty) =>
        (allowEmpty && string.IsNullOrWhiteSpace(text)) || SessionRecorder.IsValidName(text)
            ? null
            : $"名前は 1〜{SessionRecorder.MaxNameLength} 文字で入れてください";

    /// <summary>割合を小数1桁で。基準に届いていない値が基準ちょうどに見えないよう、切り捨てる。値なしは「—」。</summary>
    public static string Percent(double? percent) =>
        percent is { } p ? (Math.Floor(p * 10) / 10).ToString("0.0", Ui.Inv) : ValueFormat.NoValue;
}
