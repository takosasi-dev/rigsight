// 10 個のスキンの色・書体・角丸・線の太さの表(画面設計書 3.2・4.1・4.3)。色の値を書いてよい場所の1つ。
// 画面はこの表を直接見ず、SkinManager が作る辞書のトークン(Brush.Bg など)を DynamicResource で引く。
using System.Windows;
using RigSight.Core.Settings;

namespace RigSight.App.Themes;

public enum ValueDisplayKind { BigNumber, ArcGauge, RoundDial, Tape }
public enum NumberFrameKind { None, Tube, Bracket }

public sealed record SkinPalette(
    SkinId Id, SkinMode Mode,
    string Bg, string Side, string Surface, string Stroke, string Grid, string Text, string Sub,
    string Accent, string Temp, string Load, string Track, string ChipOn, string NavOn)
{
    public string NumberFont { get; init; } = "Consolas";
    public FontWeight NumberWeight { get; init; } = FontWeights.Normal;
    public FontStretch NumberStretch { get; init; } = FontStretches.Normal;
    public double RadiusCard { get; init; }
    public double RadiusControl { get; init; }
    public double BorderCard { get; init; } = 1;
    public double LineTemp { get; init; } = 2.0;
    /// <summary>線の光り(下に重ねる太い線の不透明度。0 は光りなし)。</summary>
    public double LineGlow { get; init; }
    /// <summary>数字の光り(下に描く輪郭の不透明度。0 は光りなし)。</summary>
    public double NumberGlow { get; init; }
    public NumberFrameKind NumberFrame { get; init; }
    public bool Scanlines { get; init; }
    /// <summary>グラフの線の下の面の不透明度。</summary>
    public double FillOpacity { get; init; }
    public bool InnerShadow { get; init; }
    public ValueDisplayKind Display { get; init; }
    /// <summary>主役のカードの、値の表示部品の列の幅。</summary>
    public double ValueColumn { get; init; } = 190;
    /// <summary>見出しの英字の字間を広げる。</summary>
    public bool SpacedHeadings { get; init; }
    /// <summary>明るい地のスキン(グラフの7本目の色を替える)。</summary>
    public bool IsLight => Mode == SkinMode.Light;
    /// <summary>Windows のハイコントラストがオンのときだけ使う上書き(押されたボタンの文字・警告の色)。</summary>
    public string? ChipOnTextOverride { get; init; }
    public string? AlertOverride { get; init; }
}

public static class SkinPalettes
{
    private const string SegoeDisplay = "Segoe UI Variable Display, Segoe UI";

    public static IReadOnlyList<SkinPalette> All { get; } =
    [
        new(SkinId.Fluent, SkinMode.Dark, "#202020", "#1C1C1C", "#2B2B2B", "#3A3A3A", "#3A3A3A", "#FFFFFF", "#C8C8C8",
            "#4CC2FF", "#FFA35C", "#3B8EEA", "#3A3A3A", "#3A3A3A", "#2D2D2D")
        { NumberFont = SegoeDisplay, NumberWeight = FontWeights.SemiBold, RadiusCard = 8, RadiusControl = 6, FillOpacity = 0.10 },

        new(SkinId.Fluent, SkinMode.Light, "#F3F3F3", "#EBEBEB", "#FFFFFF", "#E0E0E0", "#E5E5E5", "#1A1A1A", "#5D5D5D",
            "#0067C0", "#B35600", "#4A86C5", "#E5E5E5", "#E5E5E5", "#FFFFFF")
        { NumberFont = SegoeDisplay, NumberWeight = FontWeights.SemiBold, RadiusCard = 8, RadiusControl = 6, FillOpacity = 0.08 },

        new(SkinId.Gaming, SkinMode.Dark, "#0A0D12", "#0D1118", "#11161F", "#1F2A3A", "#1A2332", "#E6F1FF", "#8BA0B8",
            "#22E1FF", "#FF3EA5", "#22E1FF", "#1F2A3A", "#22E1FF", "#151C27")
        { NumberFont = "Bahnschrift", NumberWeight = FontWeights.SemiBold, RadiusCard = 3, RadiusControl = 2, LineTemp = 2.2, LineGlow = 0.28, FillOpacity = 0.14, SpacedHeadings = true },

        new(SkinId.Cockpit, SkinMode.Dark, "#0E1013", "#121519", "#181C21", "#2A3038", "#262B32", "#F2F2EE", "#A7B0BA",
            "#FFB000", "#FFB000", "#5AA9E6", "#2A3038", "#FFB000", "#1E2329")
        { RadiusCard = 14, RadiusControl = 6, InnerShadow = true, Display = ValueDisplayKind.ArcGauge, ValueColumn = 260 },

        new(SkinId.Minimal, SkinMode.Light, "#FAFAF9", "#FAFAF9", "#FFFFFF", "#E7E5E4", "#EFEDEC", "#111111", "#57534E",
            "#C8431D", "#C8431D", "#7A746F", "#EFEDEC", "#111111", "#F1F0EE")
        { NumberFont = "Bahnschrift", NumberWeight = FontWeights.Light, LineTemp = 1.6 },

        new(SkinId.Minimal, SkinMode.Dark, "#0F0F10", "#0F0F10", "#161618", "#2A2A2E", "#222225", "#F4F4F5", "#A1A1AA",
            "#FF7A45", "#FF7A45", "#71717A", "#222225", "#F4F4F5", "#1C1C1F")
        { NumberFont = "Bahnschrift", NumberWeight = FontWeights.Light, LineTemp = 1.6 },

        new(SkinId.AviationAnalog, SkinMode.Dark, "#15171A", "#111316", "#1E2124", "#33383E", "#2B3035", "#F5F5F0", "#B5BBC2",
            "#F2F2EA", "#F2F2EA", "#7FB3D5", "#33383E", "#F2F2EA", "#25292D")
        { NumberFont = "Bahnschrift", NumberWeight = FontWeights.SemiBold, NumberStretch = FontStretches.SemiCondensed, RadiusCard = 12, RadiusControl = 6, LineTemp = 1.8, InnerShadow = true, Display = ValueDisplayKind.RoundDial, ValueColumn = 268 },

        new(SkinId.GlassCockpit, SkinMode.Dark, "#000000", "#05070A", "#0A0F14", "#1F2B36", "#16202A", "#FFFFFF", "#9FB3C8",
            "#FF4FD8", "#39E079", "#2EC5FF", "#1F2B36", "#FF4FD8", "#0F1820")
        { RadiusCard = 2, RadiusControl = 2, LineTemp = 1.8, Display = ValueDisplayKind.Tape, ValueColumn = 236, SpacedHeadings = true },

        new(SkinId.HighContrast, SkinMode.Dark, "#000000", "#000000", "#000000", "#FFFFFF", "#7F7F7F", "#FFFFFF", "#FFFFFF",
            "#FFFF00", "#FFFF00", "#00FFFF", "#7F7F7F", "#FFFF00", "#000000")
        { NumberFont = "Segoe UI", NumberWeight = FontWeights.Bold, BorderCard = 2, LineTemp = 3.0 },

        new(SkinId.Nixie, SkinMode.Dark, "#0C0806", "#0A0705", "#140D09", "#2E2118", "#24190F", "#F3E6D8", "#B9A48F",
            "#FF8A2A", "#FF8A2A", "#C9A27A", "#2E2118", "#FF8A2A", "#1C130D")
        { NumberFont = "Bahnschrift", NumberWeight = FontWeights.Light, RadiusCard = 10, RadiusControl = 6, LineTemp = 1.8, LineGlow = 0.22, NumberGlow = 0.35, NumberFrame = NumberFrameKind.Tube, FillOpacity = 0.06 },

        new(SkinId.Hud, SkinMode.Dark, "#020804", "#030A05", "#04100A", "#1C4A2A", "#123320", "#B8FFC4", "#6FCF86",
            "#7CFF6B", "#7CFF6B", "#3FAF5A", "#123320", "#7CFF6B", "#082014")
        { LineTemp = 1.6, LineGlow = 0.2, NumberGlow = 0.2, NumberFrame = NumberFrameKind.Bracket, SpacedHeadings = true },

        new(SkinId.RetroTerminal, SkinMode.Dark, "#030803", "#030803", "#061006", "#1A3A1A", "#102610", "#33FF66", "#22B84A",
            "#33FF66", "#33FF66", "#1E9E40", "#102610", "#33FF66", "#0A1C0A")
        { LineTemp = 1.6, LineGlow = 0.18, NumberGlow = 0.2, Scanlines = true, FillOpacity = 0.05 },
    ];

    /// <summary>明暗を選べるのは Fluent とミニマルだけ。ほかは Dark として扱う(仕様書 9.12)。</summary>
    public static bool SupportsLight(SkinId id) => id is SkinId.Fluent or SkinId.Minimal;

    public static SkinPalette Find(SkinId id, SkinMode mode)
    {
        var wanted = SupportsLight(id) ? mode : SkinMode.Dark;
        return All.First(p => p.Id == id && p.Mode == wanted);
    }

    /// <summary>設定の画面に出す日本語の名前。</summary>
    public static string DisplayName(SkinId id) => id switch
    {
        SkinId.Fluent => "Fluent",
        SkinId.Gaming => "ゲーミング",
        SkinId.Cockpit => "計器盤",
        SkinId.Minimal => "ミニマル",
        SkinId.AviationAnalog => "航空計器",
        SkinId.GlassCockpit => "グラスコックピット",
        SkinId.HighContrast => "ハイコントラスト",
        SkinId.Nixie => "ニキシー管",
        SkinId.Hud => "HUD",
        SkinId.RetroTerminal => "レトロ端末",
        _ => id.ToString(),
    };
}
