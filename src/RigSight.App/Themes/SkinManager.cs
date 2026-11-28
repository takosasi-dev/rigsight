// スキンの表から辞書(色・ブラシ・書体・寸法のトークン)を作り、アプリの資源に差し替える。再起動なしで切り替わる。
// Windows のハイコントラストがオンの間は、設定を書き換えずにハイコントラストのスキンで描く(D-26)。
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using RigSight.Core.Settings;

namespace RigSight.App.Themes;

public static class SkinManager
{
    private static ResourceDictionary? _current;

    /// <summary>今描いているスキン(ハイコントラストの上書きの後)。</summary>
    public static SkinPalette Current { get; private set; } = SkinPalettes.Find(SkinId.Fluent, SkinMode.Dark);

    /// <summary>今のスキンがハイコントラストか(線 2 px 以上・文字 14 px 以上)。</summary>
    public static bool IsHighContrast => Current.Id == SkinId.HighContrast;

    public static event Action? Changed;

    /// <summary>設定のスキンを当てる。Windows のハイコントラストがオンなら、そちらを優先する。</summary>
    public static void Apply(SkinId id, SkinMode mode) => Apply(Application.Current.Resources, id, mode, SystemParameters.HighContrast);

    public static void Apply(ResourceDictionary target, SkinId id, SkinMode mode, bool windowsHighContrast)
    {
        var palette = windowsHighContrast ? SystemHighContrast() : SkinPalettes.Find(id, mode);
        var dict = Build(palette, TextScale());
        if (_current is not null)
        {
            target.MergedDictionaries.Remove(_current);
        }
        target.MergedDictionaries.Add(dict);
        _current = dict;
        Current = palette;
        Changed?.Invoke();
    }

    /// <summary>1つの要素の下だけに別のスキンを当てる(オーバーレイの個別のスキン・設定の見本)。</summary>
    public static ResourceDictionary BuildFor(SkinId id, SkinMode mode) =>
        Build(SystemParameters.HighContrast ? SystemHighContrast() : SkinPalettes.Find(id, mode), TextScale());

    /// <summary>ハイコントラスト(Windows がオン): 色を SystemColors から取る(画面設計書 3.4)。</summary>
    private static SkinPalette SystemHighContrast()
    {
        static string Hex(Color c) => string.Create(CultureInfo.InvariantCulture, $"#{c.R:X2}{c.G:X2}{c.B:X2}");
        var window = Hex(SystemColors.WindowColor);
        var text = Hex(SystemColors.WindowTextColor);
        var highlight = Hex(SystemColors.HighlightColor);
        var basePalette = SkinPalettes.Find(SkinId.HighContrast, SkinMode.Dark);
        return basePalette with
        {
            Bg = window, Side = window, Surface = window, NavOn = window,
            Text = text, Sub = text, Stroke = text, Grid = text, Track = text,
            Accent = highlight, Temp = highlight, ChipOn = highlight,
            Load = Hex(SystemColors.HotTrackColor),
            ChipOnTextOverride = Hex(SystemColors.HighlightTextColor),
            AlertOverride = highlight,
        };
    }

    /// <summary>Windows の「テキストのサイズ」(100〜225%)。読めなければ 1.0。</summary>
    /// <summary>試験と撮影用: Windows の「テキストのサイズ」の代わりに使う倍率(null なら Windows の値)。</summary>
    public static double? TextScaleOverride { get; set; }

    private static double TextScale()
    {
        if (TextScaleOverride is { } forced)
        {
            return forced;
        }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            return key?.GetValue("TextScaleFactor") is int v && v is >= 100 and <= 225 ? v / 100.0 : 1.0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return 1.0;
        }
    }

    public static ResourceDictionary Build(SkinPalette p, double textScale = 1.0)
    {
        var d = new ResourceDictionary();
        var hc = p.Id == SkinId.HighContrast;

        void Col(string name, string hex)
        {
            var color = Parse(hex);
            d["Color." + name] = color;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            d["Brush." + name] = brush;
        }

        Col("Bg", p.Bg);
        Col("Side", p.Side);
        Col("Surface", p.Surface);
        Col("Stroke", p.Stroke);
        Col("Grid", p.Grid);
        Col("Text", p.Text);
        Col("Sub", p.Sub);
        Col("Accent", p.Accent);
        Col("Temp", p.Temp);
        Col("Load", p.Load);
        Col("Track", p.Track);
        Col("ChipOn", p.ChipOn);
        Col("NavOn", p.NavOn);
        Col("ChipOnText", p.ChipOnTextOverride ?? ReadableOn(p.ChipOn));
        Col("AccentText", ReadableOn(p.Accent));
        if (hc)
        {
            // 警告と危険は同じ色にして、文字(「注意」「警告」)で区別する
            var alert = p.AlertOverride ?? p.Accent;
            Col("Warn", alert);
            Col("Danger", alert);
        }
        if (p.IsLight)
        {
            Col("Series7", SeriesSevenOnLight);
        }

        var body = new FontFamily("Yu Gothic UI, Meiryo UI, Segoe UI");
        d["Font.Body"] = body;
        d["Font.Number"] = new FontFamily(p.NumberFont + ", Yu Gothic UI, Meiryo UI");
        d["Font.NumberWeight"] = p.NumberWeight;
        d["Font.NumberStretch"] = p.NumberStretch;
        d["Font.Mono"] = new FontFamily("Consolas, Yu Gothic UI");

        double Size(double px) => Math.Round((hc ? Math.Max(px, 14) : px) * textScale, 1);
        d["Type.Display"] = Size(44);
        d["Type.Big"] = Size(32);
        d["Type.Title"] = Size(22);
        d["Type.Heading"] = Size(16);
        d["Type.Body"] = Size(14);
        d["Type.Table"] = Size(13);
        d["Type.Caption"] = Size(12);
        d["Type.Small"] = Size(11);
        d["Type.Scale"] = textScale;

        double Line(double px) => hc ? Math.Max(px, 2) : px;
        d["Radius.Card"] = new CornerRadius(p.RadiusCard);
        d["Radius.Control"] = new CornerRadius(p.RadiusControl);
        d["Radius.CardValue"] = p.RadiusCard;
        d["Radius.ControlValue"] = p.RadiusControl;
        d["Border.Card"] = new Thickness(Line(p.BorderCard));
        d["Border.Line"] = new Thickness(Line(1));
        d["Line.Thin"] = Line(1);
        d["Line.Temp"] = Line(p.LineTemp);
        d["Line.Load"] = Line(1.5);
        d["Line.Series"] = Line(1.5);

        d["Skin.Id"] = p.Id;
        d["Skin.IsLight"] = p.IsLight;
        d["Skin.IsHighContrast"] = hc;
        d["Skin.Display"] = p.Display;
        d["Skin.NumberFrame"] = p.NumberFrame;
        d["Skin.NumberGlow"] = p.NumberGlow;
        d["Skin.LineGlow"] = p.LineGlow;
        d["Skin.Fill"] = p.FillOpacity;
        d["Skin.Scanlines"] = p.Scanlines;
        d["Skin.InnerShadow"] = p.InnerShadow;
        d["Skin.ValueColumn"] = new GridLength(p.ValueColumn);
        d["Skin.SpacedHeadings"] = p.SpacedHeadings;
        return d;
    }

    private const string SeriesSevenOnLight = "#424242";

    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>その色の上で読みやすい方(黒か白)を返す。</summary>
    public static string ReadableOn(string backgroundHex) =>
        Contrast(Parse(backgroundHex), Parse("#000000")) >= Contrast(Parse(backgroundHex), Parse("#FFFFFF")) ? "#000000" : "#FFFFFF";

    /// <summary>WCAG のコントラスト比。</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double Ch(byte v)
            {
                var s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        var (hi, lo) = (Math.Max(Lum(a), Lum(b)), Math.Min(Lum(a), Lum(b)));
        return (hi + 0.05) / (lo + 0.05);
    }
}
