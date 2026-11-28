// settings.json の読み込みの検査(仕様書 9.8・9.12・9.14・9.17・E-24)。直した内容を文の一覧で返す。
// 画面が「保存できるか・足せるか」を確かめる判定も置く。判定は副作用なしの静的メソッド。
using RigSight.Core.Catalog;
using RigSight.Core.Model;

namespace RigSight.Core.Settings;

public static class SettingsValidator
{
    public const int MaxAliasLength = 32;
    public const int MinBig = 1, MaxBig = 2, MaxSmall = 6, MinSeries = 1, MaxSeries = 4, MaxSeriesUnits = 2;
    public const int MaxCardTitleLength = 20;
    public const int MaxPresetNameLength = 20;
    public const int MaxRowLabelLength = 12;
    public const int MaxDecimals = 2;
    public const int MaxMiniSensors = 8;
    public static IReadOnlyList<int> AllowedRangeSeconds { get; } = [60, 300, 600];

    /// <summary>オーバーレイの値で選べる単位(9.17)。"Auto" は 9.3 の単位。</summary>
    public static IReadOnlyList<string> OverlayUnits { get; } = ["Auto", "GHz", "mV", "MB", "GB", "TB", "KB/s", "MB/s", "Mbps"];

    // ---- 画面が使う判定 ----

    public static bool CanAddRule(int currentCount) => currentCount < AlertRule.MaxRules;

    /// <summary>GreaterOrEqual で clear &lt; threshold、LessOrEqual で clear &gt; threshold なら正しい向き。</summary>
    public static bool IsClearValid(Comparison comparison, double threshold, double clear) => comparison switch
    {
        Comparison.GreaterOrEqual => clear < threshold,
        Comparison.LessOrEqual => clear > threshold,
        _ => false,
    };

    public static bool IsRuleValid(AlertRule rule) =>
        IsValidRef(rule.Sensor, allowList: false)
        && Enum.IsDefined(rule.Comparison)
        && rule.SustainSeconds is >= 0 and <= 600
        && rule.CooldownSeconds is >= 0 and <= 3600
        && double.IsFinite(rule.Threshold)
        && IsClearValid(rule.Comparison, rule.Threshold, rule.Clear);

    /// <summary>「カードを足す」で足せるか。足せるのは Custom・Processes・Energy で、合わせて 12 枚まで。Processes と Energy は1枚ずつ。</summary>
    public static bool CanAddCard(IReadOnlyList<DashboardCard> cards, CardKind kind) =>
        kind is CardKind.Custom or CardKind.Processes or CardKind.Energy
        && cards.Count < DashboardSettings.MaxCards
        && (kind == CardKind.Custom || !cards.Any(c => c.Kind == kind));

    /// <summary>カード1枚が 9.14 の範囲の中か(big・small・series の個数と単位、title、rangeSeconds、gaugeRanges)。</summary>
    public static bool IsCardValid(DashboardCard card) => CardProblem(card) is null;

    /// <summary>series の単位の種類の数。役割の ID は単位が分かるので数え、センサーの鍵は数えない。</summary>
    public static int SeriesUnitCount(IEnumerable<string> refs) =>
        refs.Select(r => KindOfRef(r)).OfType<SensorKind>().Select(UnitOf).Distinct(StringComparer.Ordinal).Count();

    public static bool IsGaugeRangeValid(GaugeRange? range) =>
        range is not null && double.IsFinite(range.Min) && double.IsFinite(range.Max) && range.Min < range.Max;

    public static bool CanAddPreset(int currentCount) => currentCount < OverlaySettings.MaxPresets;

    /// <summary>最後の1つは消せない(E-43)。</summary>
    public static bool CanDeletePreset(int currentCount) => currentCount > 1;

    public static bool IsPresetNameValid(string? name) => name is { Length: >= 1 and <= MaxPresetNameLength } && !HasControl(name);

    /// <summary>プリセットを読み込みの検査にかけて、直す所が1つも無ければ true。元の実体は変えない。</summary>
    public static bool IsPresetValid(OverlayPreset preset)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<OverlayPreset>(
            System.Text.Json.JsonSerializer.Serialize(preset, SettingsStore.JsonOptions), SettingsStore.JsonOptions)!;
        var warnings = new List<string>();
        NormalizePreset(copy, "preset", warnings);
        return warnings.Count == 0;
    }

    /// <summary>別名は 1〜32 文字で制御文字を含まない(FR-14・E-24)。</summary>
    public static bool IsAliasValid(string? alias) => alias is { Length: >= 1 and <= MaxAliasLength } && !HasControl(alias);

    /// <summary>Fluent と Minimal 以外は Dark として扱う(9.12。値は書き換えない)。</summary>
    public static SkinMode EffectiveMode(SkinId skin, SkinMode mode) =>
        skin is SkinId.Fluent or SkinId.Minimal ? mode : SkinMode.Dark;

    /// <summary>
    /// 値の参照として使えるか。役割の ID(表にある物)、合成の鍵(rigsight:<合成の役割の ID>)、センサーの鍵(/ で始まる)。
    /// allowList が false なら一覧の値(Storage.Drives・Motherboard.Fans)は使えない(アラート・オーバーレイ)。
    /// </summary>
    public static bool IsValidRef(string? valueRef, bool allowList)
    {
        if (string.IsNullOrEmpty(valueRef))
        {
            return false;
        }
        if (Roles.Find(valueRef) is { } role)
        {
            return allowList || !role.IsList;
        }
        if (valueRef.StartsWith(SensorKey.SyntheticPrefix, StringComparison.Ordinal))
        {
            return Roles.Find(valueRef[SensorKey.SyntheticPrefix.Length..]) is { Synthetic: true } synthetic && (allowList || !synthetic.IsList);
        }
        return valueRef.StartsWith('/');
    }

    // ---- 読み込みの検査 ----

    /// <summary>読み込んだ設定を範囲の中に直す(その場で書き換える)。直した内容の文を返す。空の cards・presets を既定で埋めるのは警告にしない。</summary>
    public static IReadOnlyList<string> Normalize(AppSettings s)
    {
        var w = new List<string>();

        s.Sampling ??= new();
        s.Sampling.IntervalMs = OneOf(s.Sampling.IntervalMs, SamplingSettings.Allowed, 1000, "sampling.intervalMs", w);
        s.Skin = FixEnum(s.Skin, SkinId.Fluent, "skin", w);
        s.Mode = FixEnum(s.Mode, SkinMode.Dark, "mode", w);
        s.Window ??= new();

        NormalizeAliases(s, w);
        NormalizeRepresentatives(s, w);
        NormalizeLog(s, w);
        NormalizeAlerts(s, w);

        s.Tray ??= new();
        s.Mini ??= new();
        s.Mini.Sensors = CleanList(s.Mini.Sensors);
        if (s.Mini.Sensors.Count > MaxMiniSensors)
        {
            w.Add($"mini.sensors の {MaxMiniSensors} 個を超えた分を捨てました");
            s.Mini.Sensors.RemoveRange(MaxMiniSensors, s.Mini.Sensors.Count - MaxMiniSensors);
        }
        s.Mini.Opacity = Clamp(s.Mini.Opacity, 0.5, 1.0, "mini.opacity", w);

        NormalizeOverlay(s, w);
        NormalizeFps(s, w);

        s.Hotkeys ??= new();
        var hk = new HotkeySettings();
        s.Hotkeys.OverlayToggle ??= hk.OverlayToggle;
        s.Hotkeys.MiniToggle ??= hk.MiniToggle;
        s.Hotkeys.SessionToggle ??= hk.SessionToggle;
        s.Hotkeys.Marker ??= hk.Marker;
        s.Hotkeys.OverlayNextPreset ??= hk.OverlayNextPreset;

        s.Power ??= new();
        s.Power.BatteryIntervalMs = OneOf(s.Power.BatteryIntervalMs, SamplingSettings.Allowed, 2000, "power.batteryIntervalMs", w);

        s.Energy ??= new();
        if (s.Energy.PricePerKwh is { } price)
        {
            s.Energy.PricePerKwh = Clamp(price, 0.01, 1000, "energy.pricePerKwh", w);
        }

        s.AutoSession ??= new();
        var a = s.AutoSession;
        a.StartLoadPct = Clamp(a.StartLoadPct, 50, 100, "autoSession.startLoadPct", w);
        a.EndLoadPct = Clamp(a.EndLoadPct, 0, 50, "autoSession.endLoadPct", w);
        a.StartSeconds = Clamp(a.StartSeconds, 30, 600, "autoSession.startSeconds", w);
        a.EndSeconds = Clamp(a.EndSeconds, 30, 600, "autoSession.endSeconds", w);

        s.IdleAlert ??= new();
        s.IdleAlert.IdleMinutes = Clamp(s.IdleAlert.IdleMinutes, 5, 120, "idleAlert.idleMinutes", w);
        s.IdleAlert.LoadPct = Clamp(s.IdleAlert.LoadPct, 20, 100, "idleAlert.loadPct", w);

        NormalizeCards(s, w);
        NormalizeUpdate(s, w);
        NormalizeRemote(s, w);

        s.HiddenSensors = CleanList(s.HiddenSensors);
        s.Flags ??= new();
        return w;
    }

    private static void NormalizeFps(AppSettings s, List<string> w)
    {
        s.Fps ??= new();
        var (names, dropped) = Fps.ExcludedNames.Clean(s.Fps.ExcludedProcesses ?? []);
        if (dropped > 0)
        {
            w.Add($"fps.excludedProcesses の使えない名前・重複・{FpsSettings.MaxExcluded} 個を超えた分を {dropped} 個捨てました");
        }
        s.Fps.ExcludedProcesses = names;
    }

    private static void NormalizeAliases(AppSettings s, List<string> w)
    {
        s.Aliases ??= [];
        foreach (var (key, alias) in s.Aliases.ToList())
        {
            if (!IsAliasValid(alias))
            {
                s.Aliases.Remove(key);
                w.Add($"aliases の「{key}」の別名は 1〜{MaxAliasLength} 文字で制御文字を含まない必要があるため、捨てました");
            }
        }
    }

    private static void NormalizeRepresentatives(AppSettings s, List<string> w)
    {
        s.Representatives ??= [];
        foreach (var (roleId, key) in s.Representatives.ToList())
        {
            if (!Roles.IsRoleId(roleId) || string.IsNullOrEmpty(key))
            {
                s.Representatives.Remove(roleId);
                w.Add($"representatives の「{roleId}」は使えないため捨てました");
            }
        }
    }

    private static void NormalizeLog(AppSettings s, List<string> w)
    {
        s.Log ??= new();
        var log = s.Log;
        log.IntervalSeconds = OneOf(log.IntervalSeconds, LogSettings.AllowedIntervals, 5, "log.intervalSeconds", w);
        log.Target = FixEnum(log.Target, LogTarget.Representatives, "log.target", w);
        log.Selected = CleanList(log.Selected);
        if (log.RetentionDays < 0)
        {
            w.Add($"log.retentionDays の {log.RetentionDays} は使えないため 30 に戻しました");
            log.RetentionDays = 30;
        }
    }

    private static void NormalizeAlerts(AppSettings s, List<string> w)
    {
        var rules = new List<AlertRule>();
        var ids = new HashSet<Guid>();
        var source = s.Alerts ?? [];
        for (var i = 0; i < source.Count; i++)
        {
            var r = source[i];
            var path = $"alerts[{i}]";
            if (r is null || !IsValidRef(r.Sensor, allowList: false))
            {
                w.Add($"{path} のセンサー「{r?.Sensor}」は使えないため、このルールを捨てました");
                continue;
            }
            if (rules.Count >= AlertRule.MaxRules)
            {
                w.Add($"{path} はルールの上限({AlertRule.MaxRules} 個)を超えるため捨てました");
                continue;
            }
            if (r.Id == Guid.Empty || !ids.Add(r.Id))
            {
                r.Id = Guid.NewGuid();
                ids.Add(r.Id);
                w.Add($"{path} の id が重なっていたため振り直しました");
            }
            r.Comparison = FixEnum(r.Comparison, Comparison.GreaterOrEqual, $"{path}.comparison", w);
            r.SustainSeconds = Clamp(r.SustainSeconds, 0, 600, $"{path}.sustainSeconds", w);
            r.CooldownSeconds = Clamp(r.CooldownSeconds, 0, 3600, $"{path}.cooldownSeconds", w);
            if (!IsClearValid(r.Comparison, r.Threshold, r.Clear))
            {
                r.Clear = SettingsDefaults.DefaultClear(KindOfRef(r.Sensor) ?? SensorKind.Other, r.Comparison, r.Threshold);
                w.Add($"{path}.clear がしきい値の向きと合わないため既定の {r.Clear.ToString(System.Globalization.CultureInfo.InvariantCulture)} にしました");
            }
            rules.Add(r);
        }
        s.Alerts = rules;
    }

    // ---- カード(9.14) ----

    private static void NormalizeCards(AppSettings s, List<string> w)
    {
        s.Dashboard ??= new();
        var source = s.Dashboard.Cards ?? [];
        if (source.Count == 0)
        {
            s.Dashboard.Cards = SettingsDefaults.Cards();
            return;
        }
        var cards = new List<DashboardCard>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < source.Count; i++)
        {
            var c = source[i];
            var path = $"dashboard.cards[{i}]";
            if (c is null)
            {
                w.Add($"{path} が空のため捨てました");
                continue;
            }
            c.Id ??= "";
            if (!ids.Add(c.Id))
            {
                w.Add($"{path} の id「{c.Id}」が重なっているため捨てました");
                continue;
            }
            DropUnknownRefs(c, path, w);
            var problem = CardProblem(c);
            if (problem is not null)
            {
                if (SettingsDefaults.RegionalKindOf(c.Id) is { } regional)
                {
                    w.Add($"{path}(「{c.Id}」)は {problem} ため、初期の状態に戻しました");
                    c = SettingsDefaults.Card(regional);
                }
                else
                {
                    w.Add($"{path}(「{c.Id}」)は {problem} ため捨てました");
                    continue;
                }
            }
            if (c.Kind is CardKind.Processes or CardKind.Energy && cards.Any(x => x.Kind == c.Kind))
            {
                w.Add($"{path} の {c.Kind} のカードは1枚までのため捨てました");
                continue;
            }
            cards.Add(c);
        }
        foreach (var (id, kind) in SettingsDefaults.RegionalCards)
        {
            if (!cards.Any(c => c.Id == id))
            {
                w.Add($"区分のカード「{id}」が無いため、初期の状態で末尾に足しました");
                cards.Add(SettingsDefaults.Card(kind));
            }
        }
        // 区分のカードは消せないので、超えた分は区分でないカードを後ろから捨てる
        while (cards.Count > DashboardSettings.MaxCards)
        {
            var last = cards.FindLastIndex(c => SettingsDefaults.RegionalKindOf(c.Id) is null);
            w.Add($"カードが {DashboardSettings.MaxCards} 枚を超えたため「{cards[last].Id}」を捨てました");
            cards.RemoveAt(last);
        }
        s.Dashboard.Cards = cards;
    }

    /// <summary>表に無い役割の ID と、min &lt; max でない gaugeRanges の項目を捨てる。</summary>
    private static void DropUnknownRefs(DashboardCard c, string path, List<string> w)
    {
        c.Big = DropRefs(c.Big, $"{path}.big", w);
        c.Small = DropRefs(c.Small, $"{path}.small", w);
        c.Series = DropRefs(c.Series, $"{path}.series", w);
        if (c.GaugeRanges is null)
        {
            return;
        }
        foreach (var (key, range) in c.GaugeRanges.ToList())
        {
            if (!IsValidRef(key, allowList: true) || !IsGaugeRangeValid(range))
            {
                c.GaugeRanges.Remove(key);
                w.Add($"{path}.gaugeRanges の「{key}」は使えないため捨てました");
            }
        }
    }

    private static List<string> DropRefs(List<string>? refs, string path, List<string> w)
    {
        var kept = new List<string>();
        foreach (var r in refs ?? [])
        {
            if (IsValidRef(r, allowList: true))
            {
                kept.Add(r);
            }
            else
            {
                w.Add($"{path} の「{r}」は使えない値の参照のため捨てました");
            }
        }
        return kept;
    }

    /// <summary>範囲から外れていれば理由(「〜の」に続く形)、範囲の中なら null。</summary>
    private static string? CardProblem(DashboardCard c)
    {
        if (!Enum.IsDefined(c.Kind))
        {
            return "kind が分からない";
        }
        if (!Enum.IsDefined(c.Form))
        {
            return "form が分からない";
        }
        var regional = SettingsDefaults.RegionalKindOf(c.Id);
        var special = c.Kind is CardKind.Processes or CardKind.Energy;
        if (regional is { } k && c.Kind != k)
        {
            return "kind が id と合わない";
        }
        if (regional is null && c.Kind is not (CardKind.Custom or CardKind.Processes or CardKind.Energy))
        {
            return "区分の kind なのに id が区分のカードの物でない";
        }
        if (regional is not null && c.Title is not null)
        {
            return "区分のカードに title がある";
        }
        if (c.Kind == CardKind.Custom && !(c.Id.StartsWith("custom-", StringComparison.Ordinal) && Guid.TryParse(c.Id["custom-".Length..], out _)))
        {
            return "id が custom-<GUID> の形でない";
        }
        if (special && c.Id.Length == 0)
        {
            return "id が空の";
        }
        if (c.Kind == CardKind.Custom ? !IsTitleValid(c.Title) : special && c.Title is not null && !IsTitleValid(c.Title))
        {
            return $"title が 1〜{MaxCardTitleLength} 文字でない";
        }
        if (!AllowedRangeSeconds.Contains(c.RangeSeconds))
        {
            return "rangeSeconds が 60・300・600 のどれでもない";
        }
        var big = c.Big ?? [];
        var small = c.Small ?? [];
        var series = c.Series ?? [];
        if (big.Concat(small).Concat(series).Concat(c.GaugeRanges?.Keys ?? Enumerable.Empty<string>()).Any(r => !IsValidRef(r, allowList: true)))
        {
            return "使えない値の参照がある";
        }
        if (special)
        {
            return big.Count + small.Count + series.Count == 0 ? null : "big・small・series が空でない";
        }
        if (big.Count is < MinBig or > MaxBig)
        {
            return $"big が {MinBig}〜{MaxBig} 個でない";
        }
        if (small.Count > MaxSmall)
        {
            return $"small が {MaxSmall} 個を超える";
        }
        if (c.Form == CardForm.Number)
        {
            return series.Count == 0 ? null : "数字だけのカードに series がある";
        }
        if (series.Count is < MinSeries or > MaxSeries)
        {
            return $"series が {MinSeries}〜{MaxSeries} 本でない";
        }
        if (series.Any(r => RoleOfRef(r) is { IsList: true }))
        {
            return "series に一覧の値がある";
        }
        if (SeriesUnitCount(series) > MaxSeriesUnits)
        {
            return $"series の単位が {MaxSeriesUnits} 種類を超える";
        }
        if (c.GaugeRanges is not null && c.GaugeRanges.Values.Any(r => !IsGaugeRangeValid(r)))
        {
            return "gaugeRanges に min < max でない項目がある";
        }
        return null;
    }

    private static bool IsTitleValid(string? title) => title is { Length: >= 1 and <= MaxCardTitleLength } && !HasControl(title);

    // ---- オーバーレイ(9.17) ----

    private static void NormalizeOverlay(AppSettings s, List<string> w)
    {
        s.Overlay ??= new();
        var o = s.Overlay;
        var source = o.Presets ?? [];
        var presets = new List<OverlayPreset>();
        for (var i = 0; i < source.Count; i++)
        {
            if (source[i] is null)
            {
                w.Add($"overlay.presets[{i}] が空のため捨てました");
                continue;
            }
            if (presets.Count >= OverlaySettings.MaxPresets)
            {
                w.Add($"overlay.presets[{i}] はプリセットの上限({OverlaySettings.MaxPresets} 個)を超えるため捨てました");
                continue;
            }
            presets.Add(source[i]);
        }
        if (presets.Count == 0)
        {
            presets.Add(SettingsDefaults.Preset());
        }
        for (var i = 0; i < presets.Count; i++)
        {
            NormalizePreset(presets[i], $"overlay.presets[{i}]", w);
        }
        o.Presets = presets;
        if (o.ActivePreset < 0 || o.ActivePreset >= presets.Count)
        {
            w.Add($"overlay.activePreset の {o.ActivePreset} はプリセットに無いため 0 にしました");
            o.ActivePreset = 0;
        }
    }

    private static void NormalizePreset(OverlayPreset p, string path, List<string> w)
    {
        if (!IsPresetNameValid(p.Name))
        {
            var name = p.Name is { Length: > 0 } && !HasControl(p.Name) ? p.Name[..MaxPresetNameLength] : "ゲーム";
            w.Add($"{path}.name は 1〜{MaxPresetNameLength} 文字でないため「{name}」にしました");
            p.Name = name;
        }
        if (p.Skin != OverlayPreset.SameAsApp && !Enum.GetNames<SkinId>().Contains(p.Skin, StringComparer.Ordinal))
        {
            w.Add($"{path}.skin の「{p.Skin}」が分からないため {OverlayPreset.SameAsApp} に戻しました");
            p.Skin = OverlayPreset.SameAsApp;
        }
        p.Layout = FixEnum(p.Layout, OverlayLayout.Vertical, $"{path}.layout", w);
        p.Position = FixEnum(p.Position, OverlayPosition.TopLeft, $"{path}.position", w);
        p.OffsetX = Clamp(p.OffsetX, 0, 500, $"{path}.offsetX", w);
        p.OffsetY = Clamp(p.OffsetY, 0, 500, $"{path}.offsetY", w);

        p.Font ??= new();
        var font = p.Font;
        var fontDefaults = new OverlayFont();
        font.Size = Clamp(font.Size, 12, 40, $"{path}.font.size", w);
        font.Family = FixEnum(font.Family, fontDefaults.Family, $"{path}.font.family", w);
        font.Outline = FixEnum(font.Outline, fontDefaults.Outline, $"{path}.font.outline", w);
        font.OutlineColor = FixEnum(font.OutlineColor, fontDefaults.OutlineColor, $"{path}.font.outlineColor", w);

        p.Background ??= new();
        var bg = p.Background;
        bg.Color = FixColor(bg.Color, $"{path}.background.color", w);
        bg.Opacity = Clamp(bg.Opacity, 0, 0.8, $"{path}.background.opacity", w);
        bg.Radius = Clamp(bg.Radius, 0, 12, $"{path}.background.radius", w);
        bg.Padding = Clamp(bg.Padding, 0, 24, $"{path}.background.padding", w);

        p.Opacity = Clamp(p.Opacity, 0.2, 1.0, $"{path}.opacity", w);

        p.Colors ??= new();
        var colors = p.Colors;
        colors.Label = FixColor(colors.Label, $"{path}.colors.label", w);
        colors.Value = FixColor(colors.Value, $"{path}.colors.value", w);

        p.Smoothing = FixEnum(p.Smoothing, OverlaySmoothing.None, $"{path}.smoothing", w);
        p.Refresh = FixEnum(p.Refresh, OverlayRefresh.EverySample, $"{path}.refresh", w);

        var rows = new List<OverlayRow>();
        var sourceRows = p.Rows ?? [];
        for (var i = 0; i < sourceRows.Count; i++)
        {
            var row = sourceRows[i];
            var rowPath = $"{path}.rows[{i}]";
            if (row is null)
            {
                w.Add($"{rowPath} が空のため捨てました");
                continue;
            }
            if (rows.Count >= OverlayPreset.MaxRows)
            {
                w.Add($"{rowPath} は {OverlayPreset.MaxRows} 行を超えるため捨てました");
                continue;
            }
            NormalizeRow(row, rowPath, w);
            if (row.Values.Count == 0)
            {
                w.Add($"{rowPath} に使える値が無いため捨てました");
                continue;
            }
            rows.Add(row);
        }
        p.Rows = rows;
    }

    private static void NormalizeRow(OverlayRow row, string path, List<string> w)
    {
        row.Label ??= "";
        if (HasControl(row.Label))
        {
            w.Add($"{path}.label に制御文字があるため空にしました");
            row.Label = "";
        }
        else if (row.Label.Length > MaxRowLabelLength)
        {
            w.Add($"{path}.label が {MaxRowLabelLength} 文字を超えるため切り詰めました");
            row.Label = row.Label[..MaxRowLabelLength];
        }
        var values = new List<OverlayValue>();
        var source = row.Values ?? [];
        for (var i = 0; i < source.Count; i++)
        {
            var v = source[i];
            var valuePath = $"{path}.values[{i}]";
            if (v is null || !IsValidRef(v.Ref, allowList: false))
            {
                w.Add($"{valuePath} の「{v?.Ref}」は使えない値の参照のため捨てました");
                continue;
            }
            if (values.Count >= OverlayPreset.MaxValuesPerRow)
            {
                w.Add($"{valuePath} は1行 {OverlayPreset.MaxValuesPerRow} 個を超えるため捨てました");
                continue;
            }
            if (!IsUnitAllowed(v.Ref, v.Unit))
            {
                w.Add($"{valuePath}.unit の「{v.Unit}」は選べない単位のため Auto に戻しました");
                v.Unit = "Auto";
            }
            v.Decimals = Clamp(v.Decimals, 0, MaxDecimals, $"{valuePath}.decimals", w);
            values.Add(v);
        }
        row.Values = values;
    }

    /// <summary>9.17 の単位の表。役割の ID は種類で絞り、センサーの鍵は表のどれかなら認める(種類は読み込み時に分からない)。</summary>
    public static bool IsUnitAllowed(string valueRef, string? unit)
    {
        if (unit is null || !OverlayUnits.Contains(unit, StringComparer.Ordinal))
        {
            return false;
        }
        if (unit == "Auto" || KindOfRef(valueRef) is not { } kind)
        {
            return true;
        }
        return kind switch
        {
            SensorKind.Clock => unit == "GHz",
            SensorKind.Voltage => unit == "mV",
            SensorKind.Data => unit is "MB" or "TB",
            SensorKind.SmallData => unit == "GB",
            SensorKind.Throughput => unit is "KB/s" or "MB/s" or "Mbps",
            _ => false,
        };
    }

    // ---- 小さな部品 ----

    private static RoleDefinition? RoleOfRef(string valueRef) =>
        Roles.Find(valueRef)
        ?? (valueRef.StartsWith(SensorKey.SyntheticPrefix, StringComparison.Ordinal) ? Roles.Find(valueRef[SensorKey.SyntheticPrefix.Length..]) : null);

    private static SensorKind? KindOfRef(string valueRef) => RoleOfRef(valueRef)?.Kind;

    // ponytail: 9.3 の単位の表を Format.ValueFormat(担当 A)と別に持っている。統合で1つにまとめる
    private static string UnitOf(SensorKind kind) => kind switch
    {
        SensorKind.Temperature => "°C",
        SensorKind.Load or SensorKind.Control or SensorKind.Level => "%",
        SensorKind.Clock => "MHz",
        SensorKind.Voltage => "V",
        SensorKind.Current => "A",
        SensorKind.Power => "W",
        SensorKind.Fan => "RPM",
        SensorKind.Data => "GB",
        SensorKind.SmallData => "MB",
        SensorKind.Throughput => "B/s",
        SensorKind.Frequency => "Hz",
        SensorKind.TimeSpan => "s",
        SensorKind.FrameRate => "fps",
        SensorKind.FrameTime => "ms",
        _ => "",
    };

    private static bool HasControl(string text) => text.Any(char.IsControl);

    private static List<string> CleanList(List<string>? list) => [.. (list ?? []).Where(x => !string.IsNullOrEmpty(x))];

    private static string? FixColor(string? color, string path, List<string> w)
    {
        if (color is null || (color.Length == 7 && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit)))
        {
            return color;
        }
        w.Add($"{path} の「{color}」は色の形でないため、スキンの色に戻しました");
        return null;
    }

    private static T FixEnum<T>(T value, T fallback, string path, List<string> w) where T : struct, Enum
    {
        if (Enum.IsDefined(value))
        {
            return value;
        }
        w.Add($"{path} の値が分からないため {fallback} に戻しました");
        return fallback;
    }

    private static int OneOf(int value, int[] allowed, int fallback, string path, List<string> w)
    {
        if (allowed.Contains(value))
        {
            return value;
        }
        w.Add($"{path} の {value} は選べない値のため {fallback} に戻しました");
        return fallback;
    }

    private static int Clamp(int value, int min, int max, string path, List<string> w)
    {
        var c = Math.Clamp(value, min, max);
        if (c != value)
        {
            w.Add($"{path} の {value} は {min}〜{max} の外のため {c} にしました");
        }
        return c;
    }

    private static double Clamp(double value, double min, double max, string path, List<string> w)
    {
        var c = double.IsFinite(value) ? Math.Clamp(value, min, max) : max;
        if (!c.Equals(value))
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            w.Add($"{path} の {value.ToString(inv)} は {min.ToString(inv)}〜{max.ToString(inv)} の外のため {c.ToString(inv)} にしました");
        }
        return c;
    }

    /// <summary>新しい版の確認。前回の時刻は UTC にそろえ、版の形でない「知らせた版」は捨てる。</summary>
    private static void NormalizeUpdate(AppSettings s, List<string> w)
    {
        s.Update ??= new();
        if (s.Update.LastCheckedUtc is { } t)
        {
            s.Update.LastCheckedUtc = t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc);
        }
        if (s.Update.NotifiedVersion is { } v && !Update.ReleaseCheck.TryParseTag(v, out _))
        {
            s.Update.NotifiedVersion = null;
            w.Add("update.notifiedVersion は版の形でないため捨てました");
        }
    }

    /// <summary>同じ LAN から見る画面。ポートは範囲に寄せ、形の違う合言葉は捨てる(オンにした時に作り直す)。</summary>
    private static void NormalizeRemote(AppSettings s, List<string> w)
    {
        s.Remote ??= new();
        s.Remote.Port = Clamp(s.Remote.Port, RemoteSettings.MinPort, RemoteSettings.MaxPort, "remote.port", w);
        if (s.Remote.Token is { } t && !Remote.RemoteToken.IsWellFormed(t))
        {
            s.Remote.Token = null;
            w.Add("remote.token は形が違うため捨てました");
        }
    }
}
