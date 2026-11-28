// 値の表示部品(大きい数字・円弧ゲージ・丸型計器・テープ・ValueDisplay)の共通の土台。依存関係プロパティ・トークンの引き方・動き。
// トークンは自分から TryFindResource で引く(要素の下だけに別のスキンを当てた時もそのスキンで描く)。読み込み中だけスキンの変更を購読する。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RigSight.App.Themes;

namespace RigSight.App.Controls;

public abstract class ValuePart : FrameworkElement
{
    private const FrameworkPropertyMetadataOptions Redraw =
        FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;

    public static readonly DependencyProperty LabelProperty = Register(nameof(Label), typeof(string), "");
    public static readonly DependencyProperty ValueTextProperty = Register(nameof(ValueText), typeof(string), "");
    public static readonly DependencyProperty UnitProperty = Register(nameof(Unit), typeof(string), "");
    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), typeof(double?), null);
    public static readonly DependencyProperty BrushKeyProperty = Register(nameof(BrushKey), typeof(string), "Brush.Text");
    public static readonly DependencyProperty LargeProperty = Register(nameof(Large), typeof(bool), false);
    public static readonly DependencyProperty GaugeProperty = Register(nameof(Gauge), typeof(GaugeSpec), null);
    public static readonly DependencyProperty DialCaptionProperty = Register(nameof(DialCaption), typeof(string), "");

    /// <summary>針・円弧・テープの今の位置(範囲の中に詰めた値)。動きの間はここが動く。</summary>
    private static readonly DependencyProperty ShownValueProperty = DependencyProperty.Register(
        "ShownValue", typeof(double), typeof(ValuePart), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly IEasingFunction Ease = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });

    /// <summary>ValueDisplay が子の部品へ写すプロパティ。</summary>
    internal static readonly DependencyProperty[] Shared =
        [LabelProperty, ValueTextProperty, UnitProperty, ValueProperty, BrushKeyProperty, LargeProperty, GaugeProperty, DialCaptionProperty];

    private bool _hasShown;

    protected ValuePart()
    {
        Focusable = false;
        SnapsToDevicePixels = true;
        Loaded += (_, _) => SkinManager.Changed += OnSkinChanged;
        Unloaded += (_, _) => SkinManager.Changed -= OnSkinChanged;
        UpdateAutomationName();
    }

    private static DependencyProperty Register(string name, Type type, object? defaultValue) =>
        DependencyProperty.Register(name, type, typeof(ValuePart), new FrameworkPropertyMetadata(defaultValue, Redraw, OnPartChanged));

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    /// <summary>「CPU 温度」</summary>
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    /// <summary>「65.2」。値なしは「—」。</summary>
    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }

    /// <summary>「°C」</summary>
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }

    /// <summary>針・円弧・テープの位置。null は値なし。</summary>
    public double? Value { get => (double?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>"Brush.Temp" / "Brush.Load" / "Brush.Text"</summary>
    public string BrushKey { get => (string)GetValue(BrushKeyProperty); set => SetValue(BrushKeyProperty, value); }

    /// <summary>true は Type.Display、false は Type.Big。</summary>
    public bool Large { get => (bool)GetValue(LargeProperty); set => SetValue(LargeProperty, value); }

    /// <summary>null なら、どのスキンでも大きい数字。</summary>
    public GaugeSpec? Gauge { get => (GaugeSpec?)GetValue(GaugeProperty); set => SetValue(GaugeProperty, value); }

    /// <summary>丸型計器の文字盤の短いラベル(「温度 °C」)とテープの題(「CPU TEMP °C」)。</summary>
    public string DialCaption { get => (string)GetValue(DialCaptionProperty); set => SetValue(DialCaptionProperty, value); }

    /// <summary>描く値(範囲の中に詰め、動きの途中ならその位置)。</summary>
    protected double ShownValue => (double)GetValue(ShownValueProperty);

    /// <summary>描く値があるか(Value が null でない)。</summary>
    protected bool HasShownValue => _hasShown;

    /// <summary>前の値から新しい値まで動かす時間。0 なら動かさない。</summary>
    protected virtual TimeSpan Motion => TimeSpan.Zero;

    /// <summary>値の文字。空なら「—」。</summary>
    protected string ShownText => string.IsNullOrEmpty(ValueText) ? "—" : ValueText;

    private static void OnPartChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ValuePart)d).OnPartPropertyChanged(e);

    protected virtual void OnPartPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        if (e.Property == ValueProperty)
        {
            Retarget(animate: true);
        }
        else if (e.Property == GaugeProperty)
        {
            Retarget(animate: false);
        }
        if (e.Property == LabelProperty || e.Property == ValueTextProperty || e.Property == UnitProperty)
        {
            UpdateAutomationName();
        }
    }

    protected virtual void OnSkinChanged()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void Retarget(bool animate)
    {
        if (Value is not double raw || !double.IsFinite(raw))
        {
            BeginAnimation(ShownValueProperty, null);
            _hasShown = false;
            return;
        }
        // 範囲の外は端で止める(FR-60)。数字は実際の値のまま
        var target = Gauge is { } g ? Math.Clamp(raw, Math.Min(g.Min, g.Max), Math.Max(g.Min, g.Max)) : raw;
        if (animate && _hasShown && Motion > TimeSpan.Zero && SystemParameters.ClientAreaAnimation)
        {
            var animation = new DoubleAnimation(ShownValue, target, new Duration(Motion)) { EasingFunction = Ease };
            animation.Freeze();
            BeginAnimation(ShownValueProperty, animation);
        }
        else
        {
            BeginAnimation(ShownValueProperty, null);
            SetValue(ShownValueProperty, target);
        }
        _hasShown = true;
    }

    private void UpdateAutomationName()
    {
        var parts = new[] { Label, ShownText, Unit }.Where(s => !string.IsNullOrWhiteSpace(s));
        AutomationProperties.SetName(this, string.Join(" ", parts));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ValuePartAutomationPeer(this);

    // ---- トークンの引き方(無ければ代わりの値) ----

    protected Brush Res(string key) =>
        TryFindResource(key) as Brush ?? TryFindResource("Brush.Text") as Brush ?? SystemColors.WindowTextBrush;

    protected double Num(string key, double fallback) => TryFindResource(key) is double d ? d : fallback;

    protected bool Flag(string key) => TryFindResource(key) is true;

    protected FontFamily FontOf(string key) => TryFindResource(key) as FontFamily ?? SystemFonts.MessageFontFamily;

    /// <summary>ハイコントラストでは線を 2 px 以上にする(画面設計書 3.4)。</summary>
    protected double LinePx(double px) => Flag("Skin.IsHighContrast") ? Math.Max(px, 2) : px;

    /// <summary>Windows の「テキストのサイズ」の倍率。大きさの決まった部品は全体をこの倍率で描く。</summary>
    protected double TextScale => Num("Type.Scale", 1.0);

    /// <summary>決まった px の文字の大きさ(倍率を掛け、ハイコントラストでは 14 以上)。</summary>
    protected double FontPx(double px)
    {
        var size = px * TextScale;
        return Flag("Skin.IsHighContrast") ? Math.Max(size, 14) : size;
    }

    protected Typeface NumberTypeface(FontWeight? weight = null) =>
        new(FontOf("Font.Number"), FontStyles.Normal,
            weight ?? (TryFindResource("Font.NumberWeight") is FontWeight w ? w : FontWeights.Normal),
            TryFindResource("Font.NumberStretch") is FontStretch s ? s : FontStretches.Normal);

    protected FormattedText Text(string s, Typeface typeface, double size, Brush brush) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected FormattedText Text(string s, string fontKey, double size, Brush brush, FontWeight? weight = null) =>
        Text(s, new Typeface(FontOf(fontKey), FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, brush);

    protected static Brush WithOpacity(Brush brush, double opacity)
    {
        if (opacity >= 1)
        {
            return brush;
        }
        var b = brush.Clone();
        b.Opacity = opacity;
        b.Freeze();
        return b;
    }

    protected static Pen MakePen(Brush brush, double thickness, PenLineCap cap = PenLineCap.Flat)
    {
        var pen = new Pen(brush, thickness) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    /// <summary>目盛りの値の列(端の丸めの誤差を吸収する)。step が 0 以下なら空。</summary>
    internal static IEnumerable<double> Steps(double from, double to, double step)
    {
        if (!(step > 0) || !(to >= from))
        {
            yield break;
        }
        var first = Math.Ceiling(from / step - 1e-9);
        var last = Math.Floor(to / step + 1e-9);
        for (var i = first; i <= last && i - first < 10_000; i++)
        {
            // 0 の手前の負の 0 を「-0」と出さないよう 0.0 を足す
            yield return Math.Round(i * step, 9) + 0.0;
        }
    }

    internal static bool IsMultiple(double value, double step) =>
        step > 0 && Math.Abs(value / step - Math.Round(value / step)) < 1e-6;

    protected static string TickText(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private sealed class ValuePartAutomationPeer(ValuePart owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => Owner.GetType().Name;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
    }
}
