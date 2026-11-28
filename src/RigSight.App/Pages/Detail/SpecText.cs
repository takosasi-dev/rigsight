// 仕様の表(仕様書 9.5)の行を StaticInfo から組み立てる。画面の表と「仕様をコピー」のテキストの両方に使う。
// 出すのは StaticInfo にある項目だけ(製造番号の類は型に無い)。空は「取得できません」、WMI の失敗は「取得できません(理由)」。
using System.Globalization;
using System.Text;
using RigSight.Core.Format;
using RigSight.Core.Model;

namespace RigSight.App.Pages.Detail;

/// <param name="IsHeading">台やスロットの区切りの見出し(Value は空)。</param>
internal sealed record SpecLine(string Label, string Value, bool IsHeading = false);

internal static class SpecText
{
    public const string NotAvailable = "取得できません";
    public const string SerialNote = "シリアル番号は読みません。";

    /// <summary>その区分の仕様の行。loaded が false(読み終わる前)なら値は「—」。</summary>
    /// <param name="vramTotalMb">VRAM の総量(GPU Memory Total の値)。</param>
    /// <param name="diskName">ストレージで台を選んでいるとき、その台の名前(同じ名前の物だけを出す。無ければ全部)。</param>
    public static IReadOnlyList<SpecLine> For(DeviceKind device, StaticInfo info, bool loaded, double? vramTotalMb = null, string? diskName = null)
    {
        var b = new Builder(info, loaded);
        switch (device)
        {
            case DeviceKind.Cpu:
                b.List(info.Cpus, "Cpu", "CPU", (c, add) =>
                {
                    add("名前", c?.Name);
                    add("コア数", Opt(c?.Cores));
                    add("スレッド数", Opt(c?.Threads));
                    add("最大クロック", c?.MaxClockMhz is { } mhz ? Num(mhz) + " MHz" : null);
                    add("L2 キャッシュ", Cache(c?.L2CacheKb));
                    add("L3 キャッシュ", Cache(c?.L3CacheKb));
                });
                break;
            case DeviceKind.Gpu:
                b.List(info.Gpus, "Gpu", "GPU", (g, add) =>
                {
                    add("名前", g?.Name);
                    add("ドライバの版", g?.DriverVersion);
                    add("ドライバの日付", Date(g?.DriverDate));
                });
                b.Add("VRAM の総量", vramTotalMb is { } mb ? ValueFormat.FormatWithUnit(SensorKind.SmallData, mb) : null, errorKey: null);
                break;
            case DeviceKind.Motherboard:
                b.Add("メーカー", info.Board?.Manufacturer, "Board");
                b.Add("型番", info.Board?.Product, "Board");
                b.Add("版", info.Board?.Version, "Board");
                b.Add("BIOS の版", info.Bios?.Version, "Bios");
                b.Add("BIOS の日付", Date(info.Bios?.ReleaseDate), "Bios");
                break;
            case DeviceKind.Memory:
                b.List(info.Memory, "Memory", "スロット", (m, add) =>
                {
                    add("位置", m is null ? null : Join(m.DeviceLocator, m.BankLabel));
                    add("容量", m?.CapacityBytes is { } bytes ? Gib(bytes) : null);
                    add("定格速度", m?.SpeedMts is { } s ? Num(s) + " MT/s" : null);
                    add("動作速度", m?.ConfiguredSpeedMts is { } c ? Num(c) + " MT/s" : null);
                    add("メーカー", m?.Manufacturer);
                    add("型番", m?.PartNumber);
                });
                break;
            case DeviceKind.Storage:
                var disks = diskName is not null && info.Disks.Any(d => d.FriendlyName == diskName)
                    ? info.Disks.Where(d => d.FriendlyName == diskName).ToList()
                    : info.Disks;
                b.List(disks, "Disks", "ドライブ", (d, add) =>
                {
                    add("型番", d?.FriendlyName);
                    add("容量", d?.SizeBytes is { } size ? DiskSize(size) : null);
                    add("接続", d?.BusType is { } bus ? BusType(bus) : null);
                    add("ファームウェアの版", d?.FirmwareVersion);
                    add("媒体の種類", d?.MediaType is { } media ? MediaType(media) : null);
                });
                break;
        }
        return b.Lines;
    }

    /// <summary>「全体」の欄(OS と PawnIO の導入状態)。</summary>
    public static IReadOnlyList<SpecLine> Overall(StaticInfo info, PawnIoState pawn, bool loaded)
    {
        var b = new Builder(info, loaded);
        b.Add("OS の名前", info.Os?.Caption, "Os");
        b.Add("OS の版", info.Os?.Version, "Os");
        b.Add("ビルド", info.Os?.BuildNumber, "Os");
        b.Add("PawnIO", pawn.Installed ? (pawn.Version is { Length: > 0 } v ? $"入っています(版 {v})" : "入っています") : "入っていません", errorKey: null);
        return b.Lines;
    }

    /// <summary>全区分の仕様をテキストにする(FR-16)。</summary>
    public static string CopyText(StaticInfo info, PawnIoState pawn, bool loaded, double? vramTotalMb)
    {
        var sb = new StringBuilder();
        void Section(string title, IReadOnlyList<SpecLine> lines)
        {
            sb.Append('[').Append(title).Append(']').Append("\r\n");
            foreach (var l in lines)
            {
                sb.Append(l.IsHeading ? $"({l.Label})" : $"{l.Label}: {l.Value}").Append("\r\n");
            }
            sb.Append("\r\n");
        }
        Section("CPU", For(DeviceKind.Cpu, info, loaded));
        Section("GPU", For(DeviceKind.Gpu, info, loaded, vramTotalMb));
        Section("マザーボード", For(DeviceKind.Motherboard, info, loaded));
        Section("メモリ", For(DeviceKind.Memory, info, loaded));
        Section("ストレージ", For(DeviceKind.Storage, info, loaded));
        Section("全体", Overall(info, pawn, loaded));
        return sb.ToString().TrimEnd() + "\r\n";
    }

    // 9.5: BusType 7 → USB、11 → SATA、17 → NVMe。MediaType 3 → HDD、4 → SSD
    public static string BusType(int value) => value switch
    {
        7 => "USB",
        11 => "SATA",
        17 => "NVMe",
        _ => $"その他({Num(value)})",
    };

    public static string MediaType(int value) => value switch
    {
        3 => "HDD",
        4 => "SSD",
        _ => $"不明({Num(value)})",
    };

    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? Opt(int? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static string? Date(DateTime? date) => date?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

    private static string? Cache(long? kb) => kb switch
    {
        null => null,
        { } k when k >= 1024 && k % 1024 == 0 => Num(k / 1024) + " MB",
        { } k => Num(k) + " KB",
    };

    private static string Gib(long bytes) =>
        (bytes / (double)(1L << 30)).ToString(bytes % (1L << 30) == 0 ? "F0" : "F1", CultureInfo.InvariantCulture) + " GB";

    private static string DiskSize(long bytes) => bytes >= 1_000_000_000_000
        ? (bytes / 1e12).ToString("F2", CultureInfo.InvariantCulture) + " TB"
        : (bytes / 1e9).ToString("F0", CultureInfo.InvariantCulture) + " GB";

    private static string? Join(string? a, string? b) =>
        string.IsNullOrWhiteSpace(a) ? (string.IsNullOrWhiteSpace(b) ? null : b)
        : string.IsNullOrWhiteSpace(b) ? a
        : $"{a}({b})";

    private sealed class Builder(StaticInfo info, bool loaded)
    {
        public List<SpecLine> Lines { get; } = [];

        public void Add(string label, string? value, string? errorKey)
        {
            string text;
            if (!loaded)
            {
                text = ValueFormat.NoValue;
            }
            else if (errorKey is not null && info.Errors.TryGetValue(errorKey, out var reason))
            {
                text = $"{NotAvailable}({reason})";
            }
            else
            {
                text = string.IsNullOrWhiteSpace(value) ? NotAvailable : value;
            }
            Lines.Add(new SpecLine(label, text));
        }

        /// <summary>台ごとの項目。2台以上なら「<見出し> n」で区切る。0台なら項目名だけを「取得できません」で出す。</summary>
        public void List<T>(IReadOnlyList<T> items, string errorKey, string heading, Action<T?, Action<string, string?>> fill)
            where T : class
        {
            if (items.Count == 0)
            {
                fill(null, (label, value) => Add(label, value, errorKey));
                return;
            }
            for (var i = 0; i < items.Count; i++)
            {
                if (items.Count > 1)
                {
                    Lines.Add(new SpecLine($"{heading} {Num(i + 1)}", "", IsHeading: true));
                }
                fill(items[i], (label, value) => Add(label, value, errorKey));
            }
        }
    }
}
