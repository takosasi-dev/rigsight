// 電源の状態(AC かバッテリーか、バッテリーを持つか)を読む。残量や劣化は読まない。
using System.Windows.Forms;
using RigSight.Core.Model;

namespace RigSight.Sensors;

public static class PowerStatusReader
{
    public static PowerSnapshot Read()
    {
        var status = SystemInformation.PowerStatus;
        var line = status.PowerLineStatus switch
        {
            PowerLineStatus.Online => PowerLine.Ac,
            PowerLineStatus.Offline => PowerLine.Battery,
            _ => PowerLine.Unknown,
        };
        var hasBattery = !status.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery);
        return new PowerSnapshot(line, hasBattery);
    }

    /// <summary>採取用: 列挙の名前をそのまま返す。</summary>
    public static (string PowerLineStatus, string BatteryChargeStatus) ReadRaw()
    {
        var status = SystemInformation.PowerStatus;
        return (status.PowerLineStatus.ToString(), status.BatteryChargeStatus.ToString());
    }
}
