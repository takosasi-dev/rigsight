// メインウィンドウの中身(ページ)の一覧と、ページが守る約束。表示中のページだけが取得のたびに呼ばれる。
using System.Windows;
using RigSight.Core.Model;

namespace RigSight.App.Shell;

public enum PageId { Dashboard, Topology, Cpu, Gpu, Motherboard, Memory, Storage, History, Alerts, Sessions, Settings }

/// <summary>ページ(UserControl)が実装する。メインウィンドウが呼ぶ。</summary>
public interface IPage
{
    /// <summary>表示された。arg は移動のときに渡された物(設定の分類名など)。</summary>
    void OnShown(object? arg);

    /// <summary>ほかのページに切り替わった・ウィンドウが隠れた。編集中の変更はここで捨てる。</summary>
    void OnHidden();

    /// <summary>新しい取得が来た(UI スレッド)。表示中のページだけに届く。</summary>
    void OnSample(SampleBatch batch);

    /// <summary>センサーの一覧・別名・代表センサーが変わった(再スキャン・設定の変更)。</summary>
    void OnCatalogChanged();
}

/// <summary>ページの間の移動。ダッシュボードのカード → 詳細、通知 → 詳細、などに使う。</summary>
public interface INavigator
{
    void Go(PageId page, object? arg = null);
    PageId Current { get; }
}

public static class PageInfo
{
    public static string Title(PageId id) => id switch
    {
        PageId.Dashboard => "ダッシュボード",
        PageId.Topology => "構成図",
        PageId.Cpu => "CPU",
        PageId.Gpu => "GPU",
        PageId.Motherboard => "マザーボード",
        PageId.Memory => "メモリ",
        PageId.Storage => "ストレージ",
        PageId.History => "履歴",
        PageId.Alerts => "アラート",
        PageId.Sessions => "セッション",
        PageId.Settings => "設定",
        _ => id.ToString(),
    };

    public static string IconKey(PageId id) => "Icon." + id;

    public static DeviceKind? Device(PageId id) => id switch
    {
        PageId.Cpu => DeviceKind.Cpu,
        PageId.Gpu => DeviceKind.Gpu,
        PageId.Motherboard => DeviceKind.Motherboard,
        PageId.Memory => DeviceKind.Memory,
        PageId.Storage => DeviceKind.Storage,
        _ => null,
    };

    public static PageId ForDevice(DeviceKind device) => device switch
    {
        DeviceKind.Cpu => PageId.Cpu,
        DeviceKind.Gpu => PageId.Gpu,
        DeviceKind.Motherboard => PageId.Motherboard,
        DeviceKind.Memory => PageId.Memory,
        _ => PageId.Storage,
    };
}
