// GPU のハードウェアごとに、使用率(Load の GPU Core)と VRAM の使用率(GPU Memory Used ÷ GPU Memory Total)を拾う。
// 代表センサーの Gpu.* は主の GPU だけなので使わず、名前と種類で台ごとに引く(INTERFACES 3 の担当 D)。
using RigSight.Core.Catalog;
using RigSight.Core.Model;

namespace RigSight.Core.Sessions;

/// <param name="LoadPct">使用率。値なしは null。</param>
/// <param name="VramPct">VRAM の使用率。総量が取れない・0 なら null。</param>
internal sealed record GpuReading(string HardwareIdentifier, string Name, double? LoadPct, double? VramPct);

internal static class GpuReadings
{
    public static List<GpuReading> Read(ISensorDirectory directory, SampleBatch batch)
    {
        var list = new List<GpuReading>();
        foreach (var hw in directory.Sensors.Where(s => s.Device == DeviceKind.Gpu && !s.Key.IsSynthetic).GroupBy(s => s.HardwareIdentifier))
        {
            double? Value(SensorKind kind, string name) =>
                hw.FirstOrDefault(s => s.Kind == kind && s.LhmName == name) is { } s ? batch.Values.GetValueOrDefault(s.Key) : null;

            var used = Value(SensorKind.SmallData, "GPU Memory Used");
            var total = Value(SensorKind.SmallData, "GPU Memory Total");
            double? vram = used is { } u && total is { } t && t > 0 ? 100.0 * u / t : null;
            list.Add(new GpuReading(hw.Key, hw.First().HardwareName, Value(SensorKind.Load, "GPU Core"), vram));
        }
        return list;
    }
}
