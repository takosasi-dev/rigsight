// SensorCatalog・Synthesizer・Aliases の試験(AC-6・AC-7・AC-10、E-28・E-30)。
// センサーの名前は Support の RealDesktop(実機で採った名前)を元にし、マザーボード・ストレージは仕様書 9.4 の仮の名前を使う。
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Catalog;

internal static class CatalogFixture
{
    public static readonly Dictionary<string, string> None = [];

    public static List<SensorInfo> WithSynthetics(FakeSensorSource source) =>
        [.. source.Sensors, .. new Synthesizer(source.Sensors).Sensors];

    public static SensorCatalog Catalog(FakeSensorSource source,
        Dictionary<string, string>? aliases = null, Dictionary<string, string>? manual = null) =>
        new(WithSynthetics(source), aliases ?? None, manual ?? None);

    public static Dictionary<SensorKey, double?> Values(FakeSensorSource source)
    {
        var values = new Dictionary<SensorKey, double?>(source.Read(DateTime.UnixEpoch).Values);
        new Synthesizer(source.Sensors).AddTo(values);
        return values;
    }

    public static void AddStorage(FakeSensorSource s, string hw, string name, double? temp)
    {
        s.Add(DeviceKind.Storage, SensorKind.Temperature, "Temperature", $"{hw}/temperature/0", temp, name, hw, "Storage");
        s.Add(DeviceKind.Storage, SensorKind.Load, "Used Space", $"{hw}/load/0", 41.5, name, hw, "Storage");
        s.Add(DeviceKind.Storage, SensorKind.Level, "Percentage Used", $"{hw}/level/1", 3, name, hw, "Storage");
    }
}

public sealed class SensorCatalogTests
{
    private static SensorKey Key(string id) => new(id);

    [Theory]
    [InlineData(RoleIds.CpuTemperature, "/intelcpu/0/temperature/10")] // Core Max が先に並んでも CPU Package
    [InlineData(RoleIds.CpuLoad, "/intelcpu/0/load/0")]
    [InlineData(RoleIds.CpuPower, "/intelcpu/0/power/0")]              // 同じ名前の温度とは種類で分ける
    [InlineData(RoleIds.CpuClock, "rigsight:Cpu.Clock")]
    [InlineData(RoleIds.CpuMaxCoreLoad, "rigsight:Cpu.MaxCoreLoad")]
    [InlineData(RoleIds.GpuTemperature, "/gpu-nvidia/0/temperature/0")]
    [InlineData(RoleIds.GpuHotSpot, "/gpu-nvidia/0/temperature/2")]
    [InlineData(RoleIds.GpuLoad, "/gpu-nvidia/0/load/0")]
    [InlineData(RoleIds.GpuPower, "/gpu-nvidia/0/power/0")]
    [InlineData(RoleIds.GpuVramUsed, "/gpu-nvidia/0/smalldata/1")]
    [InlineData(RoleIds.GpuVramTotal, "/gpu-nvidia/0/smalldata/2")]
    [InlineData(RoleIds.MemoryUsed, "/ram/data/0")]                     // 先に並ぶ /vram ではなく /ram
    [InlineData(RoleIds.MemoryLoad, "/ram/load/0")]
    [InlineData(RoleIds.MemoryAvailable, "/ram/data/1")]
    [InlineData(RoleIds.MotherboardTemperature, null)]                  // 自動選択しない
    [InlineData(RoleIds.MotherboardFans, null)]                         // 一覧の役割
    [InlineData(RoleIds.StorageDrives, null)]
    [InlineData(RoleIds.StorageFirstTemperature, null)]                 // ストレージが無い
    public void Representative_RealDesktop_AutoSelects(string roleId, string? expected)
    {
        var catalog = CatalogFixture.Catalog(FakeSensorSource.RealDesktop());
        Assert.Equal(expected is null ? null : Key(expected), catalog.Representative(roleId));
    }

    [Fact]
    public void Representative_CandidatesInOrder_FirstHitWins()
    {
        // CPU Package が無ければ次の候補(Core (Tctl/Tdie))、それも無ければ Core Max
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Cpu, SensorKind.Temperature, "Core Max", "/amdcpu/0/temperature/3", 60);
        s.Add(DeviceKind.Cpu, SensorKind.Temperature, "Core (Tctl/Tdie)", "/amdcpu/0/temperature/2", 61);
        Assert.Equal(Key("/amdcpu/0/temperature/2"), CatalogFixture.Catalog(s).Representative(RoleIds.CpuTemperature));
        s.Remove(Key("/amdcpu/0/temperature/2"));
        Assert.Equal(Key("/amdcpu/0/temperature/3"), CatalogFixture.Catalog(s).Representative(RoleIds.CpuTemperature));
    }

    [Fact]
    public void Representative_KindDiffers_IsNotMatched()
    {
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Cpu, SensorKind.Power, "CPU Package", "/intelcpu/0/power/0", 65);
        var catalog = CatalogFixture.Catalog(s);
        Assert.Null(catalog.Representative(RoleIds.CpuTemperature));
        Assert.Equal(Key("/intelcpu/0/power/0"), catalog.Representative(RoleIds.CpuPower));
    }

    [Fact]
    public void Representative_Manual_BeatsAuto()
    {
        var manual = new Dictionary<string, string> { [RoleIds.CpuTemperature] = "/intelcpu/0/temperature/0" };
        var catalog = CatalogFixture.Catalog(FakeSensorSource.RealDesktop(), manual: manual);
        Assert.Equal(Key("/intelcpu/0/temperature/0"), catalog.Representative(RoleIds.CpuTemperature));
        Assert.Equal(Key("/intelcpu/0/temperature/0"), catalog.Resolve(RoleIds.CpuTemperature));
    }

    [Fact]
    public void Representative_ManualMissingFromList_KeepsManualKeyAndDoesNotFallBack()
    {
        // FR-59: 今の PC に無い物は「—」(Resolve が null)。自動選択(CPU Package)に置き換えず、設定も変えない
        var manual = new Dictionary<string, string> { [RoleIds.CpuTemperature] = "/intelcpu/9/temperature/0" };
        var catalog = CatalogFixture.Catalog(FakeSensorSource.RealDesktop(), manual: manual);
        Assert.Equal(Key("/intelcpu/9/temperature/0"), catalog.Representative(RoleIds.CpuTemperature));
        Assert.Null(catalog.Resolve(RoleIds.CpuTemperature));
        Assert.DoesNotContain(Key("/intelcpu/9/temperature/0"), catalog.RepresentativeKeys);
        Assert.DoesNotContain(Key("/intelcpu/0/temperature/10"), catalog.RepresentativeKeys);
        Assert.Equal("/intelcpu/9/temperature/0", manual[RoleIds.CpuTemperature]);
        Assert.Single(manual);
    }

    [Fact]
    public void Representative_ManualMotherboardTemperature_IsUsed()
    {
        var s = FakeSensorSource.RealDesktop();
        var t = s.Add(DeviceKind.Motherboard, SensorKind.Temperature, "Temperature #1", "/lpc/nct6798d/0/temperature/0", 35,
            "Nuvoton NCT6798D", "/lpc/nct6798d/0", "SuperIO");
        var catalog = CatalogFixture.Catalog(s, manual: new() { [RoleIds.MotherboardTemperature] = t.Identifier });
        Assert.Equal(t, catalog.Representative(RoleIds.MotherboardTemperature));
    }

    [Fact]
    public void Representative_MemoryWithoutRam_UsesWholeDevice()
    {
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Memory, SensorKind.Data, "Memory Used", "/vram/data/2", 42, "Virtual Memory");
        Assert.Equal(Key("/vram/data/2"), CatalogFixture.Catalog(s).Representative(RoleIds.MemoryUsed));
    }

    [Fact]
    public void Representative_IntegratedFirstThenNvidia_UsesNvidia()
    {
        // D-30: 内蔵 + 外付け(E-28)。並びで内蔵が先でも外付けを主にする
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Gpu, SensorKind.Load, "GPU Core", "/gpu-intel-integrated/0/load/0", 3, "Intel UHD Graphics 770",
            hardwareType: "GpuIntel");
        s.Add(DeviceKind.Gpu, SensorKind.Load, "GPU Core", "/gpu-nvidia/0/load/0", 90, "NVIDIA GeForce RTX 4060 Laptop GPU",
            hardwareType: "GpuNvidia");
        var catalog = CatalogFixture.Catalog(s);
        Assert.Equal("/gpu-nvidia/0", catalog.PrimaryGpuHardwareId);
        Assert.Equal(Key("/gpu-nvidia/0/load/0"), catalog.Representative(RoleIds.GpuLoad));
        Assert.Equal(2, catalog.Units(DeviceKind.Gpu).Count);
    }

    [Fact]
    public void Representative_IntegratedOnly_UsesIt()
    {
        // D-30: 内蔵 GPU だけ
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Gpu, SensorKind.Load, "GPU Core", "/gpu-intel-integrated/0/load/0", 3, "Intel Iris Xe Graphics",
            hardwareType: "GpuIntel");
        var catalog = CatalogFixture.Catalog(s);
        Assert.Equal("/gpu-intel-integrated/0", catalog.PrimaryGpuHardwareId);
        Assert.Equal(Key("/gpu-intel-integrated/0/load/0"), catalog.Representative(RoleIds.GpuLoad));
    }

    [Fact]
    public void Representative_SecondaryGpuOnlyHasName_IsNotTaken()
    {
        // 主の GPU の中だけから選ぶ
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Gpu, SensorKind.Load, "GPU Core", "/gpu-nvidia/0/load/0", 50, "RTX", hardwareType: "GpuNvidia");
        s.Add(DeviceKind.Gpu, SensorKind.Power, "GPU Power", "/gpu-intel-integrated/0/power/0", 5, "UHD", hardwareType: "GpuIntel");
        Assert.Null(CatalogFixture.Catalog(s).Representative(RoleIds.GpuPower));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    public void Representative_CoreCounts_SameRoles(int cores)
    {
        // D-30: 6 コア + 外付け、8 コア + 外付け
        var catalog = CatalogFixture.Catalog(FakeSensorSource.RealDesktop(cores));
        Assert.Equal(Key($"/intelcpu/0/temperature/{cores + 2}"), catalog.Representative(RoleIds.CpuTemperature));
        Assert.Equal(Key("/gpu-nvidia/0/load/0"), catalog.Representative(RoleIds.GpuLoad));
    }

    [Fact]
    public void AnyRepresentativeAssigned_NoNameMatches_IsFalse()
    {
        // E-30: 合成(CPU のクロック)だけ当たっても「選んでください」を出す
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Cpu, SensorKind.Clock, "CPU Core #1", "/intelcpu/0/clock/1", 4000);
        s.Add(DeviceKind.Cpu, SensorKind.Temperature, "Some Sensor", "/intelcpu/0/temperature/0", 50);
        var catalog = CatalogFixture.Catalog(s);
        Assert.NotNull(catalog.Representative(RoleIds.CpuClock));
        Assert.False(catalog.AnyRepresentativeAssigned);
        Assert.True(CatalogFixture.Catalog(FakeSensorSource.RealDesktop()).AnyRepresentativeAssigned);
    }

    [Fact]
    public void AnyRepresentativeAssigned_ManualPickMissingFromList_IsTrue()
    {
        // 手で選んだ物は今の PC に無くても「選んである」。帯は出さず、値は「—」(FR-59)
        var catalog = new SensorCatalog([], CatalogFixture.None,
            new Dictionary<string, string> { [RoleIds.CpuTemperature] = "/intelcpu/9/temperature/0" });
        Assert.True(catalog.AnyRepresentativeAssigned);
        Assert.Null(catalog.Resolve(RoleIds.CpuTemperature));
    }

    [Fact]
    public void AnyRepresentativeAssigned_EmptyList_IsFalse() =>
        Assert.False(new SensorCatalog([], CatalogFixture.None, CatalogFixture.None).AnyRepresentativeAssigned);

    [Fact]
    public void Resolve_References_MapToKeysInList()
    {
        var catalog = CatalogFixture.Catalog(FakeSensorSource.RealDesktop());
        Assert.Equal(Key("/intelcpu/0/load/0"), catalog.Resolve(RoleIds.CpuLoad));
        Assert.Equal(Key("/gpu-nvidia/0/fan/1"), catalog.Resolve("/gpu-nvidia/0/fan/1"));
        Assert.Equal(Key("rigsight:Cpu.Clock"), catalog.Resolve("rigsight:Cpu.Clock"));
        Assert.Null(catalog.Resolve("/nothing/0/load/0"));
        Assert.Null(catalog.Resolve(RoleIds.MotherboardTemperature));
        Assert.Null(catalog.Resolve(RoleIds.StorageDrives));
        Assert.Null(catalog.Resolve(RoleIds.MotherboardFans));
        Assert.Null(catalog.Resolve("rigsight:Storage.FirstTemperature"));
    }

    [Fact]
    public void RepresentativeKeys_RealDesktop_TableOrderNoListNoDuplicates()
    {
        var manual = new Dictionary<string, string> { [RoleIds.GpuHotSpot] = "/gpu-nvidia/0/temperature/0" }; // GPU 温度と同じ鍵
        var catalog = CatalogFixture.Catalog(FakeSensorSource.RealDesktop(), manual: manual);
        Assert.Equal(
        [
            Key("/intelcpu/0/temperature/10"), Key("/intelcpu/0/load/0"), Key("/intelcpu/0/power/0"),
            Key("rigsight:Cpu.Clock"), Key("rigsight:Cpu.MaxCoreLoad"),
            Key("/gpu-nvidia/0/temperature/0"), Key("/gpu-nvidia/0/load/0"), Key("/gpu-nvidia/0/power/0"),
            Key("/gpu-nvidia/0/smalldata/1"), Key("/gpu-nvidia/0/smalldata/2"),
            Key("/ram/data/0"), Key("/ram/load/0"), Key("/ram/data/1"),
        ], catalog.RepresentativeKeys);
    }

    [Theory]
    [InlineData("", "GPU Fan 1")]            // 0 文字なら LHM の名前
    [InlineData("   ", "GPU Fan 1")]
    [InlineData("前のファン", "前のファン")]
    [InlineData("12345678901234567890123456789012", "12345678901234567890123456789012")]  // 32 文字は使う
    [InlineData("123456789012345678901234567890123", "GPU Fan 1")]                        // 33 文字は捨てる
    [InlineData("前の\tファン", "GPU Fan 1")]                                             // 制御文字
    public void DisplayName_Alias_ValidatedOrLhmName(string alias, string expected)
    {
        var catalog = CatalogFixture.Catalog(FakeSensorSource.RealDesktop(),
            aliases: new() { ["/gpu-nvidia/0/fan/1"] = alias });
        Assert.Equal(expected, catalog.DisplayName(Key("/gpu-nvidia/0/fan/1")));
    }

    [Fact]
    public void DisplayName_UnknownKeyAndSynthetic_Fallbacks()
    {
        var catalog = CatalogFixture.Catalog(FakeSensorSource.RealDesktop());
        Assert.Equal("/nothing/0/load/0", catalog.DisplayName(Key("/nothing/0/load/0")));
        Assert.Equal("CPU クロック", catalog.DisplayName(Key("rigsight:Cpu.Clock")));
    }

    [Fact]
    public void ByDeviceAndUnits_Cpu_IncludeSyntheticOnlyInByDevice()
    {
        var catalog = CatalogFixture.Catalog(FakeSensorSource.RealDesktop());
        Assert.Contains(catalog.ByDevice(DeviceKind.Cpu), s => s.Key == Key("rigsight:Cpu.MaxCoreLoad"));
        Assert.DoesNotContain(catalog.ByDevice(DeviceKind.Cpu), s => s.Device != DeviceKind.Cpu);
        var unit = Assert.Single(catalog.Units(DeviceKind.Cpu));
        Assert.Equal(new HardwareUnit("/intelcpu/0", "Example CPU 8-Core", "Cpu"), unit);
        Assert.Equal(["/vram", "/ram"], catalog.Units(DeviceKind.Memory).Select(u => u.HardwareIdentifier));
    }

    [Fact]
    public void Drives_TwoStorage_OneRowEach()
    {
        var s = new FakeSensorSource();
        CatalogFixture.AddStorage(s, "/nvme/0", "Samsung SSD 980 1TB", 38);
        CatalogFixture.AddStorage(s, "/nvme/1", "Samsung SSD 980 1TB", null);
        var catalog = CatalogFixture.Catalog(s);
        var rows = catalog.Drives(CatalogFixture.Values(s));
        Assert.Equal(
        [
            new DriveRow("/nvme/0", "Samsung SSD 980 1TB", 38, 41.5, null, 3),
            new DriveRow("/nvme/1", "Samsung SSD 980 1TB", null, 41.5, null, 3),
        ], rows);
        Assert.Null(catalog.Representative(RoleIds.StorageDrives));
    }

    [Fact]
    public void Fans_ZeroAndNoValue_AreLeftOut()
    {
        var s = new FakeSensorSource();
        const string hw = "/lpc/nct6798d/0";
        var f1 = s.Add(DeviceKind.Motherboard, SensorKind.Fan, "Fan #1", $"{hw}/fan/0", 812, "Nuvoton NCT6798D", hw, "SuperIO");
        s.Add(DeviceKind.Motherboard, SensorKind.Fan, "Fan #2", $"{hw}/fan/1", 0, "Nuvoton NCT6798D", hw, "SuperIO");
        s.Add(DeviceKind.Motherboard, SensorKind.Fan, "Fan #3", $"{hw}/fan/2", null, "Nuvoton NCT6798D", hw, "SuperIO");
        s.Add(DeviceKind.Gpu, SensorKind.Fan, "GPU Fan 1", "/gpu-nvidia/0/fan/1", 1392, "RTX", hardwareType: "GpuNvidia");
        var catalog = CatalogFixture.Catalog(s, aliases: new() { [f1.Identifier] = "CPU ファン" });
        Assert.Equal([new FanRow(f1, "CPU ファン", 812)], catalog.Fans(CatalogFixture.Values(s)));
    }

    [Fact]
    public void Fans_AllNoValue_IsEmpty()
    {
        // AC-7: ファン一覧は元が全部値なしなら値なし(空)
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Motherboard, SensorKind.Fan, "Fan #1", "/lpc/nct6798d/0/fan/0", null, "Nuvoton", "/lpc/nct6798d/0", "SuperIO");
        s.Add(DeviceKind.Motherboard, SensorKind.Fan, "Fan #2", "/lpc/nct6798d/0/fan/1", double.NaN, "Nuvoton", "/lpc/nct6798d/0", "SuperIO");
        Assert.Empty(CatalogFixture.Catalog(s).Fans(CatalogFixture.Values(s)));
    }
}

public sealed class SynthesizerTests
{
    [Fact]
    public void AddTo_RealDesktop_ComputesAllThree()
    {
        var s = FakeSensorSource.RealDesktop(cores: 2);
        s.Add(DeviceKind.Cpu, SensorKind.Clock, "Bus Speed", "/intelcpu/0/clock/0", 100);
        s.Values[new("/intelcpu/0/load/2")] = 91;   // Core #1 Thread #1
        s.Values[new("/intelcpu/0/load/1")] = 99;   // CPU Core Max は除く
        s.Add(DeviceKind.Cpu, SensorKind.Load, "Core Max", "/intelcpu/0/load/99", 100);
        CatalogFixture.AddStorage(s, "/nvme/0", "SSD A", 38);
        CatalogFixture.AddStorage(s, "/nvme/1", "SSD B", 45);
        var values = CatalogFixture.Values(s);
        Assert.Equal((4210 + 4220) / 2.0, values[RoleIds.SyntheticKey(RoleIds.CpuClock)]);   // Bus Speed を除く
        Assert.Equal(91, values[RoleIds.SyntheticKey(RoleIds.CpuMaxCoreLoad)]);
        Assert.Equal(38, values[RoleIds.SyntheticKey(RoleIds.StorageFirstTemperature)]);     // 最初のストレージだけ
    }

    [Fact]
    public void AddTo_AllSourcesNoValue_IsNull()
    {
        // AC-7
        var s = FakeSensorSource.RealDesktop(cores: 2);
        foreach (var info in s.Sensors.Where(i => i.Device == DeviceKind.Cpu))
        {
            s.Values[info.Key] = double.NaN;
        }
        CatalogFixture.AddStorage(s, "/nvme/0", "SSD A", null);
        var values = CatalogFixture.Values(s);
        Assert.True(values.ContainsKey(RoleIds.SyntheticKey(RoleIds.CpuClock)));
        Assert.Null(values[RoleIds.SyntheticKey(RoleIds.CpuClock)]);
        Assert.Null(values[RoleIds.SyntheticKey(RoleIds.CpuMaxCoreLoad)]);
        Assert.Null(values[RoleIds.SyntheticKey(RoleIds.StorageFirstTemperature)]);
    }

    [Fact]
    public void AddTo_SomeSourcesNoValue_AveragesTheRest()
    {
        var s = FakeSensorSource.RealDesktop(cores: 2);
        s.Values[new("/intelcpu/0/clock/1")] = null;
        Assert.Equal(4220, CatalogFixture.Values(s)[RoleIds.SyntheticKey(RoleIds.CpuClock)]);
    }

    [Fact]
    public void Sensors_NoSources_NoSyntheticInfo()
    {
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Memory, SensorKind.Load, "Memory", "/ram/load/0", 50, "Total Memory");
        Assert.Empty(new Synthesizer(s.Sensors).Sensors);
        var values = CatalogFixture.Values(s);
        Assert.DoesNotContain(values.Keys, k => k.IsSynthetic);
    }

    [Fact]
    public void Sensors_FirstStorageHasNoTemperature_NoSyntheticTemperature()
    {
        var s = new FakeSensorSource();
        s.Add(DeviceKind.Storage, SensorKind.Load, "Used Space", "/hdd/0/load/0", 50, "HDD", "/hdd/0", "Storage");
        CatalogFixture.AddStorage(s, "/nvme/0", "SSD", 40);
        Assert.Empty(new Synthesizer(s.Sensors).Sensors);
    }

    [Fact]
    public void Sensors_Infos_UseRoleLabelAndRigSightHardware()
    {
        var infos = new Synthesizer(FakeSensorSource.RealDesktop().Sensors).Sensors;
        Assert.Equal(["rigsight:Cpu.Clock", "rigsight:Cpu.MaxCoreLoad"], infos.Select(i => i.Key.Identifier));
        Assert.All(infos, i => Assert.Equal("RigSight", i.HardwareName));
        Assert.Equal(["CPU クロック", "最も高いコアの使用率"], infos.Select(i => i.LhmName));
        Assert.Equal([SensorKind.Clock, SensorKind.Load], infos.Select(i => i.Kind));
        Assert.All(infos, i => Assert.Equal(DeviceKind.Cpu, i.Device));
    }
}

public sealed class AliasesTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("a", true)]
    [InlineData("12345678901234567890123456789012", true)]
    [InlineData("123456789012345678901234567890123", false)]
    [InlineData("a\nb", false)]
    [InlineData("a\u0007", false)]
    public void IsValid_LengthAndControlChars_Decide(string? alias, bool expected) =>
        Assert.Equal(expected, Aliases.IsValid(alias));

    [Fact]
    public void DisplayName_Invalid_FallsBackToLhmName()
    {
        Assert.Equal("CPU Package", Aliases.DisplayName("", "CPU Package"));
        Assert.Equal("CPU", Aliases.DisplayName("CPU", "CPU Package"));
    }
}
