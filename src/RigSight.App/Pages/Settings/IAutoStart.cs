// 自動起動のタスク(仕様書 9.10)の窓口。中身は常駐の担当が Host に作り、統合のときに SettingsPage.AutoStart へつなぐ。
namespace RigSight.App.Pages.Settings;

public interface IAutoStart
{
    /// <summary>タスクが実在するか。</summary>
    bool Exists { get; }

    /// <summary>タスクに登録してある exe のパス。無ければ null。</summary>
    string? RegisteredPath { get; }

    /// <summary>登録してあるパスが今の exe と同じか(E-25)。</summary>
    bool PathMatches { get; }

    /// <summary>タスクを作る(今のパスで上書き)。失敗したら理由の1行目、成功は null。</summary>
    string? Enable();

    /// <summary>タスクを消す。失敗したら理由の1行目、成功は null。</summary>
    string? Disable();
}
