// 設定の分類の中身(View)に渡す物: 部品の組み立てと、保存の関数(失敗したらページが赤字を出して画面を読み直す)。
// 設定の実体は読み直しで替わるので、View は Settings を覚えずに毎回ここから読む。
using RigSight.App.Services;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings;

public sealed class SettingsContext(AppServices services, Func<bool> commit)
{
    public AppServices Services { get; } = services;

    public AppSettings Settings => Services.Settings;

    /// <summary>保存して各部品に当てる。失敗したら false(ページが理由を出し、値を保存前に戻す)。</summary>
    public bool Commit() => commit();
}
