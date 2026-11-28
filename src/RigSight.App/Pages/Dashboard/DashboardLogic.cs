// ダッシュボードの WPF に依らない部分: 値の参照の状態(未設定・—)、カードの状態の優先順、値の文字列、編集の写しの操作。
// 画面(DashboardPage・CardView・EditPanel)はここの判定だけを使い、上限と範囲は SettingsValidator の判定に任せる。
using System.Globalization;
using System.Text.Json;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Dashboard;

/// <summary>値の参照1つの今の状態。Unassigned は「未設定」(選べる候補がある)、Missing は「—」(今の PC に無い)。</summary>
internal enum RefState { Ok, Unassigned, Missing, Loading }

/// <summary>カードの中身の出し方。上から順に優先する。</summary>
internal enum CardState { Loading, Failed, NoSensorsInDevice, AllMissing, Normal }

internal sealed record ValueRef(string Ref, string Label, SensorKind? Kind, SensorKey? Key, RefState State, RoleDefinition? Role, DeviceKind? Device)
{
    public bool IsList => Role is { IsList: true };
}

internal static class DashboardLogic
{
    public const string Unassigned = "未設定";
    public const string FailedPrefix = "取得できませんでした: ";
    public const string NoSensorsInDevice = "この区分のセンサーは見つかりませんでした";
    public const string CardSensorsMissing = "このカードのセンサーが見つかりません";
    public const string TooManyCards = "カードは 12 枚までです";
    public const string ResetConfirm = "ダッシュボードの並びと中身を初期の状態に戻します。足したカードも消えます。戻しますか?";
    public const string EnergyNote = "CPU と GPU の電力だけの目安。PC 全体の消費電力ではない。";
    public const string CustomDefaultTitle = "自由なカード";

    public static string DeleteConfirm(string name) => $"「{name}」のカードを消します。消しますか?";

    /// <summary>区分のカードの区分。自由・重いプロセス・電力量は null。</summary>
    public static DeviceKind? DeviceOf(CardKind kind) => kind switch
    {
        CardKind.Cpu => DeviceKind.Cpu,
        CardKind.Gpu => DeviceKind.Gpu,
        CardKind.Motherboard => DeviceKind.Motherboard,
        CardKind.Memory => DeviceKind.Memory,
        CardKind.Storage => DeviceKind.Storage,
        _ => null,
    };

    public static RoleDefinition? RoleOf(string valueRef) =>
        Roles.Find(valueRef)
        ?? (valueRef.StartsWith(SensorKey.SyntheticPrefix, StringComparison.Ordinal) ? Roles.Find(valueRef[SensorKey.SyntheticPrefix.Length..]) : null);

    /// <summary>その区分で、手で選べる同じ種類のセンサー(合成を除く)。</summary>
    public static IReadOnlyList<SensorInfo> Candidates(SensorCatalog catalog, DeviceKind device, SensorKind kind) =>
        [.. catalog.ByDevice(device).Where(s => s.Kind == kind && !s.Key.IsSynthetic)];

    /// <summary>値の参照を今の一覧で引く。loading の間は全部 Loading。</summary>
    public static ValueRef Resolve(string valueRef, SensorCatalog catalog, bool loading)
    {
        if (RoleOf(valueRef) is { } role)
        {
            RefState state;
            SensorKey? key = null;
            if (role.IsList)
            {
                var exists = role.Id == RoleIds.StorageDrives
                    ? catalog.Units(DeviceKind.Storage).Count > 0
                    : catalog.ByDevice(DeviceKind.Motherboard).Any(s => s.Kind == SensorKind.Fan && !s.Key.IsSynthetic);
                state = exists ? RefState.Ok : RefState.Missing;
            }
            else
            {
                key = catalog.Resolve(valueRef);
                var chosen = Roles.IsRoleId(valueRef) ? catalog.Representative(valueRef) : new SensorKey(valueRef);
                state = key is not null ? RefState.Ok
                    // 割り当てが無く、選べる候補があるときだけ「未設定」。手で選んだ鍵が今の一覧に無いときは「—」(FR-59)
                    : chosen is null && !role.Synthetic && Candidates(catalog, role.Device, role.Kind).Count > 0 ? RefState.Unassigned
                    : RefState.Missing;
            }
            return new ValueRef(valueRef, role.Label, role.Kind, key, loading ? RefState.Loading : state, role, role.Device);
        }
        var sensorKey = new SensorKey(valueRef);
        var info = catalog.Find(sensorKey);
        return new ValueRef(valueRef, catalog.DisplayName(sensorKey), info?.Kind, info is null ? null : sensorKey,
            loading ? RefState.Loading : info is null ? RefState.Missing : RefState.Ok, null, info?.Device);
    }

    /// <summary>カードの状態。区分の失敗 → 読み込み前 → 区分のセンサーが 0 個 → 値が全部無い(E-31)→ ふつう。</summary>
    public static CardState StateOf(DashboardCard card, IReadOnlyList<DeviceStatus> statuses, SensorCatalog catalog, out string? reason)
    {
        reason = null;
        var device = DeviceOf(card.Kind);
        if (device is { } d && statuses.FirstOrDefault(s => s.Device == d) is { Opened: false } failed)
        {
            reason = FirstLine(failed.ErrorFirstLine ?? "");
            return CardState.Failed;
        }
        if (statuses.Count == 0)
        {
            return CardState.Loading;
        }
        if (device is { } dev && catalog.ByDevice(dev).Count == 0)
        {
            return CardState.NoSensorsInDevice;
        }
        if (card.Kind is CardKind.Processes or CardKind.Energy)
        {
            return CardState.Normal;
        }
        var refs = card.Big.Concat(card.Small).Concat(card.Series).Distinct(StringComparer.Ordinal).ToList();
        return refs.Count > 0 && refs.All(r => Resolve(r, catalog, loading: false).State == RefState.Missing)
            ? CardState.AllMissing
            : CardState.Normal;
    }

    /// <summary>全区分が取得失敗か(中央に理由と「再スキャン」)。</summary>
    public static bool AllFailed(IReadOnlyList<DeviceStatus> statuses, out string reason)
    {
        reason = FirstLine(statuses.FirstOrDefault(s => !s.Opened)?.ErrorFirstLine ?? "");
        return statuses.Count > 0 && statuses.All(s => !s.Opened);
    }

    public static string FirstLine(string text)
    {
        var i = text.IndexOfAny(['\r', '\n']);
        return i < 0 ? text : text[..i];
    }

    // ---- 文字列 ----

    /// <summary>VRAM の「使用量 / 総量」(MB を GB に直して小数1桁)。総量が無ければ使用量だけ。使用量が無ければ「—」。</summary>
    public static string VramText(double? usedMb, double? totalMb) =>
        usedMb is not { } used || !double.IsFinite(used) ? ValueFormat.NoValue
        : totalMb is { } total && double.IsFinite(total) ? $"{Gb(used / 1024)} / {Gb(total / 1024)}"
        : Gb(used / 1024);

    /// <summary>メモリの「使用量 / 合計」(合計 = 使用量 + 空き。GB、小数1桁)。空きが無ければ使用量だけ。</summary>
    public static string MemoryText(double? usedGb, double? availableGb) =>
        usedGb is not { } used || !double.IsFinite(used) ? ValueFormat.NoValue
        : availableGb is { } free && double.IsFinite(free) ? $"{Gb(used)} / {Gb(used + free)}"
        : Gb(used);

    private static string Gb(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

    /// <summary>ドライブの健康状態。Remaining Life があれば「残り寿命」、無くて Percentage Used があれば「寿命の消費」(100 から引かない)。</summary>
    public static string DriveHealth(DriveRow row) =>
        row.RemainingLifePct is { } life ? $"残り寿命 {Whole(life)} %"
        : row.PercentageUsedPct is { } used ? $"寿命の消費 {Whole(used)} %"
        : ValueFormat.NoValue;

    private static string Whole(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("F0", CultureInfo.InvariantCulture);

    /// <summary>セッションのボタンの文字。</summary>
    public static string SessionButtonText(TimeSpan? elapsed) =>
        elapsed is { } e ? $"セッションを終える({ValueFormat.Format(SensorKind.TimeSpan, Math.Max(0, e.TotalSeconds))})" : "セッションを始める";

    /// <summary>プロセスのワーキングセット(1 GB 以上は GB の小数1桁、未満は MB の整数)。</summary>
    public static string ProcessMemory(double bytes) =>
        bytes >= 1L << 30
            ? (bytes / (1L << 30)).ToString("F1", CultureInfo.InvariantCulture) + " GB"
            : (bytes / (1L << 20)).ToString("F0", CultureInfo.InvariantCulture) + " MB";

    public static string Kwh(double? kwh) => kwh is { } v ? v.ToString("F2", CultureInfo.InvariantCulture) : ValueFormat.NoValue;

    public static string Yen(double? yen) => yen is { } v ? v.ToString("N0", CultureInfo.InvariantCulture) + " 円" : ValueFormat.NoValue;

    /// <summary>区分のカードの中では、ラベルの頭の区分名(「CPU 温度」の「CPU」、「メモリ使用量」の「メモリ」)を省く。</summary>
    public static string ShortLabel(string label, string? cardTitle) =>
        cardTitle is { Length: > 0 } t && label.StartsWith(t, StringComparison.Ordinal) && label[t.Length..].TrimStart() is { Length: > 0 } rest ? rest : label;

    /// <summary>丸型計器の文字盤のラベル(「温度 °C」)とテープの題(「CPU TEMP °C」)。</summary>
    public static string DialCaption(SensorKind kind, DeviceKind? device, bool tape)
    {
        var unit = ValueFormat.Unit(kind);
        if (!tape)
        {
            return $"{ValueFormat.KindLabel(kind)} {unit}".Trim();
        }
        var head = device switch
        {
            DeviceKind.Cpu => "CPU",
            DeviceKind.Gpu => "GPU",
            DeviceKind.Motherboard => "MB",
            DeviceKind.Memory => "MEM",
            DeviceKind.Storage => "DRV",
            _ => "",
        };
        var what = kind switch
        {
            SensorKind.Temperature => "TEMP",
            SensorKind.Load => "LOAD",
            SensorKind.Clock => "CLK",
            SensorKind.Power => "PWR",
            SensorKind.Fan => "FAN",
            SensorKind.Control => "CTRL",
            SensorKind.Level => "LVL",
            _ => "",
        };
        return $"{head} {what} {unit}".Trim();
    }

    // ---- 編集の写し ----

    /// <summary>カードの深い写し(List と Dictionary まで)。</summary>
    public static List<DashboardCard> Clone(IEnumerable<DashboardCard> cards) =>
        JsonSerializer.Deserialize<List<DashboardCard>>(JsonSerializer.Serialize(cards.ToList(), SettingsStore.JsonOptions), SettingsStore.JsonOptions) ?? [];

    /// <summary>今の設定のカード(空なら初期の5枚)。</summary>
    public static List<DashboardCard> CardsOf(AppSettings settings) =>
        settings.Dashboard.Cards.Count > 0 ? settings.Dashboard.Cards : SettingsDefaults.Cards();

    /// <summary>グラフ付き(左の列)か。重いプロセスと電力量の目安は数字の列。</summary>
    public static bool IsLeft(DashboardCard card) => card.Form == CardForm.Graph && card.Kind is not (CardKind.Processes or CardKind.Energy);

    /// <summary>消せるカード(区分のカード以外)。</summary>
    public static bool IsDeletable(DashboardCard card) => SettingsDefaults.RegionalKindOf(card.Id) is null;

    /// <summary>同じ列の中で1つ上(-1)・下(+1)のカードと入れ替えられるなら、その相手の位置。できなければ -1。</summary>
    public static int MoveTarget(IReadOnlyList<DashboardCard> cards, int index, int direction)
    {
        var left = IsLeft(cards[index]);
        for (var i = index + direction; i >= 0 && i < cards.Count; i += direction)
        {
            if (IsLeft(cards[i]) == left)
            {
                return i;
            }
        }
        return -1;
    }

    public static bool Move(List<DashboardCard> cards, int index, int direction)
    {
        var target = MoveTarget(cards, index, direction);
        if (target < 0)
        {
            return false;
        }
        (cards[index], cards[target]) = (cards[target], cards[index]);
        return true;
    }

    /// <summary>「カードを足す」の新しいカード。足せない(12 枚・1枚ずつ)なら null。</summary>
    public static DashboardCard? NewCard(IReadOnlyList<DashboardCard> cards, CardKind kind)
    {
        if (!SettingsValidator.CanAddCard(cards, kind))
        {
            return null;
        }
        var card = new DashboardCard { Id = SettingsDefaults.NewCardId(), Kind = kind, Form = CardForm.Number, RangeSeconds = 60 };
        if (kind == CardKind.Custom)
        {
            card.Title = CustomDefaultTitle;
            card.Big = [RoleIds.CpuTemperature];
        }
        return card;
    }

    /// <summary>表示の形を替える。数字だけにしたら系列を空にし、グラフ付きにしたら系列を足せる値から1本入れる(入れられなければ替えない)。</summary>
    public static bool SetForm(DashboardCard card, CardForm form, Func<string, SensorKind?> kindOf)
    {
        if (card.Form == form)
        {
            return true;
        }
        if (form == CardForm.Number)
        {
            card.Series = [];
            card.Form = form;
            return true;
        }
        var first = card.Big.Concat(card.Small).FirstOrDefault(r => RoleOf(r) is not { IsList: true } && kindOf(r) is not null);
        if (first is null)
        {
            return false;
        }
        card.Series = [first];
        card.Form = form;
        return true;
    }
}
