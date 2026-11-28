// 構成図の場面(担当 P2)。topology は README の画像に使うので、名前と大きさ(1280 × 860)を変えない。
// ファンの列・マザーボードの温度が未設定・基準を超えた印(注意と警告)・狭い窓・ノート PC。
using RigSight.App.Shell;
using RigSight.Core.Catalog;

namespace RigSight.Shots;

public static partial class Scenes
{
    private static void AddTopology(List<Scene> list)
    {
        list.Add(new("topology", 1280, 860, "構成図(マザーボードを頂点にした組織図。回っているファンの列つき)", () => Page(PageId.Topology)));
        list.Add(new("topology-narrow", 1024, 700, "構成図(最小の大きさ)", () => Page(PageId.Topology)) { AllSkins = false });
        list.Add(new("topology-laptop", 1280, 860, "構成図(マザーボードのセンサーが無い PC。ファンの列も無い)", () => Page(PageId.Topology, withMotherboard: false)) { AllSkins = false });
        list.Add(new("topology-unassigned", 1280, 860, "構成図(マザーボードの温度が未設定。押すとセンサーを選ぶメニュー)",
            () => Page(PageId.Topology, configure: s => s.Representatives.Remove(RoleIds.MotherboardTemperature))) { AllSkins = false });
        list.Add(new("topology-alerts", 1280, 860, "構成図(CPU は解除値を超えて「注意」、GPU はしきい値を超えて「警告」の印)",
            () => Page(PageId.Topology, configure: s =>
            {
                foreach (var rule in s.Alerts.Where(r => r.Sensor == RoleIds.CpuTemperature))
                {
                    rule.Threshold = 80;
                    rule.Clear = 75;
                }
            })) { AllSkins = false });
    }
}
