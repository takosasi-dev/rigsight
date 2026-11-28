// settings.json の形(仕様書 9.12・9.8・9.14・9.17)。読み書きと検査は SettingsStore が受け持つ。
// 画面から書き換えるので可変のクラスにしている。知らない欄は Extra に残して書き戻す。
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RigSight.Core.Settings;

public enum SkinId { Fluent, Gaming, Cockpit, Minimal, AviationAnalog, GlassCockpit, HighContrast, Nixie, Hud, RetroTerminal }
public enum SkinMode { Dark, Light }
public enum LogTarget { Representatives, All, Selected }
public enum Comparison { GreaterOrEqual, LessOrEqual }
public enum CardKind { Cpu, Gpu, Motherboard, Memory, Storage, Custom, Processes, Energy }
public enum CardForm { Graph, Number }
public enum OverlayLayout { Vertical, Horizontal }
public enum OverlayPosition { TopLeft, TopCenter, TopRight, BottomLeft, BottomCenter, BottomRight }
public enum OverlayFontFamily { Skin, Mono, Bold }
public enum OverlayOutline { None, Thin, Thick }
public enum OutlineColor { Black, White }
public enum OverlaySmoothing { None, Avg2s, Avg5s }
public enum OverlayRefresh { EverySample, Every2, Every4 }

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public SamplingSettings Sampling { get; set; } = new();
    public SkinId Skin { get; set; } = SkinId.Fluent;
    public SkinMode Mode { get; set; } = SkinMode.Dark;
    public bool CloseToTray { get; set; } = true;
    public WindowSettings Window { get; set; } = new();
    /// <summary>センサーの鍵 → 別名(1〜32 文字)。</summary>
    public Dictionary<string, string> Aliases { get; set; } = [];
    /// <summary>役割の ID → 手で選んだセンサーの鍵。</summary>
    public Dictionary<string, string> Representatives { get; set; } = [];
    public LogSettings Log { get; set; } = new();
    public List<AlertRule> Alerts { get; set; } = [];
    public TraySettings Tray { get; set; } = new();
    public MiniSettings Mini { get; set; } = new();
    public OverlaySettings Overlay { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public PowerSettings Power { get; set; } = new();
    public EnergySettings Energy { get; set; } = new();
    public AutoSessionSettings AutoSession { get; set; } = new();
    public IdleAlertSettings IdleAlert { get; set; } = new();
    public DashboardSettings Dashboard { get; set; } = new();
    public FpsSettings Fps { get; set; } = new();
    public UpdateSettings Update { get; set; } = new();
    public RemoteSettings Remote { get; set; } = new();
    public List<string> HiddenSensors { get; set; } = [];
    public FirstRunFlags Flags { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class SamplingSettings
{
    public static readonly int[] Allowed = [250, 500, 1000, 2000, 5000];
    public int IntervalMs { get; set; } = 1000;
}

public sealed class WindowSettings
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 860;
    public bool Maximized { get; set; }
}

public sealed class LogSettings
{
    public static readonly int[] AllowedIntervals = [5, 10, 30, 60];
    public bool Enabled { get; set; } = true;
    public int IntervalSeconds { get; set; } = 5;
    public LogTarget Target { get; set; } = LogTarget.Representatives;
    public List<string> Selected { get; set; } = [];
    /// <summary>null は既定の場所(データのフォルダの logs)。</summary>
    public string? Folder { get; set; }
    /// <summary>0 は消さない。</summary>
    public int RetentionDays { get; set; } = 30;
}

public sealed class AlertRule
{
    public const int MaxRules = 32;
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; }
    /// <summary>値の参照(役割の ID かセンサーの鍵)。</summary>
    public string Sensor { get; set; } = "";
    public Comparison Comparison { get; set; } = Comparison.GreaterOrEqual;
    public double Threshold { get; set; }
    public double Clear { get; set; }
    public int SustainSeconds { get; set; } = 10;
    public int CooldownSeconds { get; set; } = 300;
}

public sealed class TraySettings
{
    /// <summary>null は CPU の温度の代表センサー。</summary>
    public string? Sensor { get; set; }
}

public sealed class MiniSettings
{
    public List<string> Sensors { get; set; } = [];
    public bool Topmost { get; set; } = true;
    public double Opacity { get; set; } = 0.9;
    public double? Left { get; set; }
    public double? Top { get; set; }
}

public sealed class OverlaySettings
{
    public const int MaxPresets = 5;
    public int ActivePreset { get; set; }
    public List<OverlayPreset> Presets { get; set; } = [];
}

public sealed class OverlayPreset
{
    public const int MaxRows = 8;
    public const int MaxValuesPerRow = 3;
    public string Name { get; set; } = "ゲーム";
    /// <summary>"SameAsApp" か SkinId の名前。</summary>
    public string Skin { get; set; } = SameAsApp;
    public const string SameAsApp = "SameAsApp";
    public OverlayLayout Layout { get; set; } = OverlayLayout.Vertical;
    public OverlayPosition Position { get; set; } = OverlayPosition.TopLeft;
    public int OffsetX { get; set; } = 16;
    public int OffsetY { get; set; } = 16;
    public string? MonitorDeviceName { get; set; }
    public OverlayFont Font { get; set; } = new();
    public OverlayBackground Background { get; set; } = new();
    public double Opacity { get; set; } = 1.0;
    public OverlayColors Colors { get; set; } = new();
    public OverlaySmoothing Smoothing { get; set; } = OverlaySmoothing.None;
    public OverlayRefresh Refresh { get; set; } = OverlayRefresh.EverySample;
    public List<OverlayRow> Rows { get; set; } = [];
}

public sealed class OverlayFont
{
    public int Size { get; set; } = 16;
    public OverlayFontFamily Family { get; set; } = OverlayFontFamily.Skin;
    public OverlayOutline Outline { get; set; } = OverlayOutline.Thin;
    public OutlineColor OutlineColor { get; set; } = OutlineColor.Black;
}

public sealed class OverlayBackground
{
    /// <summary>null はスキンの色。それ以外は #RRGGBB。</summary>
    public string? Color { get; set; }
    public double Opacity { get; set; } = 0.4;
    public int Radius { get; set; } = 4;
    public int Padding { get; set; } = 8;
}

public sealed class OverlayColors
{
    public string? Label { get; set; }
    public string? Value { get; set; }
    public bool UseAlertColors { get; set; } = true;
}

public sealed class OverlayRow
{
    /// <summary>空なら最初の値の表示名。</summary>
    public string Label { get; set; } = "";
    public bool Sparkline { get; set; }
    public List<OverlayValue> Values { get; set; } = [];
}

public sealed class OverlayValue
{
    public string Ref { get; set; } = "";
    /// <summary>"Auto" か 9.17 の表の単位。</summary>
    public string Unit { get; set; } = "Auto";
    public int Decimals { get; set; } = 1;
    public bool ShowUnit { get; set; } = true;
}

public sealed class HotkeySettings
{
    public string OverlayToggle { get; set; } = "Ctrl+Alt+O";
    public string MiniToggle { get; set; } = "Ctrl+Alt+M";
    public string SessionToggle { get; set; } = "Ctrl+Alt+S";
    public string Marker { get; set; } = "Ctrl+Alt+K";
    public string OverlayNextPreset { get; set; } = "Ctrl+Alt+P";
}

public sealed class PowerSettings
{
    public int BatteryIntervalMs { get; set; } = 2000;
}

public sealed class EnergySettings
{
    /// <summary>円/kWh。null は金額を出さない。</summary>
    public double? PricePerKwh { get; set; }
}

public sealed class AutoSessionSettings
{
    public bool Enabled { get; set; } = true;
    public int StartLoadPct { get; set; } = 80;
    public int StartSeconds { get; set; } = 120;
    public int EndLoadPct { get; set; } = 30;
    public int EndSeconds { get; set; } = 180;
}

public sealed class IdleAlertSettings
{
    public bool Enabled { get; set; }
    public int IdleMinutes { get; set; } = 10;
    public int LoadPct { get; set; } = 50;
    public int SustainMinutes { get; set; } = 5;
}

public sealed class DashboardSettings
{
    public const int MaxCards = 12;
    /// <summary>空なら初期の5枚(仕様書 9.14)。</summary>
    public List<DashboardCard> Cards { get; set; } = [];
}

public sealed class DashboardCard
{
    public string Id { get; set; } = "";
    public CardKind Kind { get; set; }
    public string? Title { get; set; }
    public CardForm Form { get; set; }
    public bool Hidden { get; set; }
    public List<string> Big { get; set; } = [];
    public List<string> Small { get; set; } = [];
    public List<string> Series { get; set; } = [];
    public int RangeSeconds { get; set; } = 60;
    public Dictionary<string, GaugeRange>? GaugeRanges { get; set; }
}

public sealed class GaugeRange
{
    public double Min { get; set; }
    public double Max { get; set; }
}

/// <summary>FPS の計測(仕様書には無い追加機能)。既定はオフ。</summary>
public sealed class FpsSettings
{
    public const int MaxExcluded = 32;
    public bool Enabled { get; set; }
    /// <summary>対象にしないプロセスの名前(exe の名前。大文字小文字は区別しない)。</summary>
    public List<string> ExcludedProcesses { get; set; } = [];
}

/// <summary>新しい版の確認(仕様書には無い追加機能)。既定はオフで、オンのときだけ通信する。</summary>
public sealed class UpdateSettings
{
    public bool CheckDaily { get; set; }
    public DateTime? LastCheckedUtc { get; set; }
    /// <summary>もう知らせた版(同じ版を何度も通知しない)。</summary>
    public string? NotifiedVersion { get; set; }
}

/// <summary>同じ LAN から見る画面(仕様書には無い追加機能)。既定はオフで、オンのときだけ待ち受ける。</summary>
public sealed class RemoteSettings
{
    public const int DefaultPort = 28080;
    public const int MinPort = 1024;
    public const int MaxPort = 65535;
    public bool Enabled { get; set; }
    public int Port { get; set; } = DefaultPort;
    /// <summary>URL に入れる合言葉。初めてオンにした時に作る。</summary>
    public string? Token { get; set; }
}

/// <summary>仕様書の例には無いが、「初回だけ」の動作を覚えるために要る印。</summary>
public sealed class FirstRunFlags
{
    public bool TrayHintShown { get; set; }
    public bool ExampleRulesCreated { get; set; }
}
