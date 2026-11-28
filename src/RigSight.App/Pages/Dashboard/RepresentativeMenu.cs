// 代表センサーを選ぶメニュー(ダッシュボードの値と構成図の「未設定」で共通)。
// 項目は同じ区分・同じ種類のセンサーで、今の代表に印を付ける。最後に「自動に戻す」(手で選んでいるときだけ押せる)。
using System.Windows.Controls;
using RigSight.App.Services;
using RigSight.Core.Catalog;
using RigSight.Core.Model;

namespace RigSight.App.Pages.Dashboard;

/// <param name="Key">選ぶセンサー。null は「自動に戻す」。</param>
internal sealed record RepresentativeEntry(string Header, SensorKey? Key, bool Checked, bool Enabled);

internal static class RepresentativeMenu
{
    public const string BackToAuto = "自動に戻す";

    /// <summary>メニューの項目。候補が無ければ空(メニューを付けない)。</summary>
    public static IReadOnlyList<RepresentativeEntry> Entries(SensorCatalog catalog, IReadOnlyDictionary<string, string> manual, RoleDefinition role)
    {
        var candidates = DashboardLogic.Candidates(catalog, role.Device, role.Kind);
        if (candidates.Count == 0)
        {
            return [];
        }
        var multiUnit = catalog.Units(role.Device).Count > 1;
        var current = catalog.Representative(role.Id);
        var entries = candidates
            .Select(s => new RepresentativeEntry(
                multiUnit ? $"{catalog.DisplayName(s.Key)}({s.HardwareName})" : catalog.DisplayName(s.Key),
                s.Key, current == s.Key, true))
            .ToList();
        entries.Add(new RepresentativeEntry(BackToAuto, null, false, manual.ContainsKey(role.Id)));
        return entries;
    }

    /// <summary>
    /// 選んだ代表を保存する。保存に失敗したら、メモリの設定をファイルの中身に戻す(詳細のページと同じ。画面と保存した中身を食い違わせない)。
    /// 失敗の理由は保存の所で applog に書かれる。
    /// </summary>
    internal static bool Choose(Func<bool> save, Action revert)
    {
        if (save())
        {
            return true;
        }
        revert();
        return false;
    }

    /// <summary>メニューを作る。候補が無ければ null。</summary>
    public static ContextMenu? Build(AppServices services, RoleDefinition role)
    {
        var entries = Entries(services.Catalog, services.Settings.Representatives, role);
        if (entries.Count == 0)
        {
            return null;
        }
        var menu = new ContextMenu();
        foreach (var entry in entries)
        {
            if (entry.Key is null)
            {
                menu.Items.Add(new Separator());
            }
            var item = new MenuItem { Header = entry.Header, IsChecked = entry.Checked, IsEnabled = entry.Enabled };
            var key = entry.Key;
            item.Click += (_, _) => Choose(() => services.SetRepresentative(role.Id, key), services.ReloadSettings);
            menu.Items.Add(item);
        }
        return menu;
    }
}
