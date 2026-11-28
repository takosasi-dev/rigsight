// オーバーレイの中身(仕様書 9.17・FR-41・FR-72〜FR-84、画面設計書 8.2)。窓に依らない部品で、設定のプレビューと本物の窓が使う。
// プリセットと最新の値から行を組み、文字は輪郭(縁取り)を重ねて描く。値をならすのは表示だけで、アラートの色は生の値で決める。
// 横一列は与えられた幅で行の区切りごとに折り返し、高さに収まらなければ収まる行までと「…」を出す。
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using RigSight.App.Services;
using RigSight.App.Themes;
using RigSight.Core.Alerts;
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.App.Windows;

public sealed class OverlayView : FrameworkElement
{
    public const double LabelMinWidth = 44, RowGap = 2, ItemGap = 8, SparkWidth = 60, SparkHeight = 16, SparkSeconds = 30;
    public const double BracketPad = 10, SeparatorGap = 10;
    public static readonly TimeSpan AlertDuration = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan NameDuration = TimeSpan.FromSeconds(2);

    private readonly AppServices _services;
    private readonly Dictionary<SensorKey, double?> _raw = [];
    private readonly Dictionary<SensorKey, double?> _shown = [];
    private readonly Dictionary<string, Brush> _customBrushes = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _alertTimer;
    private readonly DispatcherTimer _nameTimer;
    private OverlayPreset? _preset;
    private ResourceDictionary? _skinDict;
    private string _skinKey = "";
    private Smoother? _smoother;
    private (OverlaySmoothing Mode, int IntervalMs) _smootherKey;
    private DateTime _lastBatchAt;
    private long _samples;
    private string? _alert;
    private string? _name;
    private Frame? _frame;

    public OverlayView(AppServices services)
    {
        _services = services;
        IsHitTestVisible = false;
        Focusable = false;
        SnapsToDevicePixels = true;
        _alertTimer = new DispatcherTimer { Interval = AlertDuration };
        _alertTimer.Tick += (_, _) => { _alertTimer.Stop(); _alert = null; Redraw(); };
        _nameTimer = new DispatcherTimer { Interval = NameDuration };
        _nameTimer.Tick += (_, _) => { _nameTimer.Stop(); _name = null; Redraw(); };
        Loaded += (_, _) => SkinManager.Changed += OnSkinChanged;
        Unloaded += (_, _) => SkinManager.Changed -= OnSkinChanged;
    }

    /// <summary>今描いているプリセットに出す行があるか。</summary>
    public bool HasRows => _preset is { Rows.Count: > 0 };

    /// <summary>プリセットを当てる(スキン・ならし方・不透明度)。最新の値ですぐ描き直す。</summary>
    public void SetPreset(OverlayPreset preset)
    {
        _preset = preset;
        ApplySkin(force: false);
        var key = (preset.Smoothing, _services.EffectiveIntervalMs);
        if (key != _smootherKey)
        {
            _smoother = preset.Smoothing == OverlaySmoothing.None ? null : new Smoother(preset.Smoothing, key.EffectiveIntervalMs);
            _smootherKey = key;
            _shown.Clear();
            _lastBatchAt = default;
        }
        Opacity = preset.Opacity;
        if (_services.Hub.Latest is { } latest)
        {
            Push(latest);
        }
        Redraw();
    }

    /// <summary>取得ごとに呼ぶ。ならしは毎回進め、描き直しは更新の間隔(FR-84)ごと。</summary>
    public void OnSample(SampleBatch batch)
    {
        if (_preset is null)
        {
            return;
        }
        Push(batch);
        _samples++;
        // 取得間隔は 250 ms 以上なので、取得ごとに描いても 1 秒に 4 回を超えない
        var every = _preset.Refresh switch { OverlayRefresh.Every2 => 2, OverlayRefresh.Every4 => 4, _ => 1 };
        if (_samples % every == 0)
        {
            Redraw();
        }
    }

    /// <summary>最下行に「[アラート] 表示名 現在値」を 10 秒出す(FR-31)。</summary>
    public void ShowAlert(AlertFiring firing)
    {
        var kind = _services.Catalog.Find(firing.Key)?.Kind ?? SensorKind.Other;
        _alert = $"[アラート] {firing.DisplayName} {ValueFormat.FormatWithUnit(kind, firing.Value)}";
        _alertTimer.Stop();
        _alertTimer.Start();
        Redraw();
    }

    /// <summary>プリセットの名前を左上に 2 秒出す(FR-83)。</summary>
    public void ShowPresetName(string name)
    {
        _name = name;
        _nameTimer.Stop();
        _nameTimer.Start();
        Redraw();
    }

    /// <summary>時限の表示(アラート・名前)を消す。隠すときに呼ぶ。</summary>
    public void ClearTransient()
    {
        _alertTimer.Stop();
        _nameTimer.Stop();
        _alert = null;
        _name = null;
    }

    private void OnSkinChanged()
    {
        ApplySkin(force: true);
        Redraw();
    }

    private void Redraw()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void Push(SampleBatch batch)
    {
        if (_preset is null || batch.UtcAt == _lastBatchAt)
        {
            return;
        }
        _lastBatchAt = batch.UtcAt;
        var catalog = _services.Catalog;
        var seen = new HashSet<SensorKey>();
        foreach (var row in _preset.Rows)
        {
            foreach (var v in row.Values)
            {
                if (catalog.Resolve(v.Ref) is { } key && seen.Add(key))
                {
                    var raw = batch.Values.GetValueOrDefault(key);
                    _raw[key] = raw;
                    _shown[key] = _smoother is { } s ? s.Push(key, raw) : raw;
                }
            }
        }
    }

    /// <summary>個別のスキンなら、その辞書をこの要素の下にだけ当てる(本体のスキンは変えない)。</summary>
    private void ApplySkin(bool force)
    {
        SkinId? id = _preset is { } p && p.Skin != OverlayPreset.SameAsApp && Enum.TryParse<SkinId>(p.Skin, out var parsed) ? parsed : null;
        var mode = id is { } i ? SettingsValidator.EffectiveMode(i, _services.Settings.Mode) : SkinMode.Dark;
        var key = id is null ? "" : $"{id}/{mode}";
        if (!force && key == _skinKey)
        {
            return;
        }
        _skinKey = key;
        if (_skinDict is not null)
        {
            Resources.MergedDictionaries.Remove(_skinDict);
            _skinDict = null;
        }
        if (id is { } skin)
        {
            _skinDict = SkinManager.BuildFor(skin, mode);
            Resources.MergedDictionaries.Add(_skinDict);
        }
    }

    // ---- 組み立て ----

    protected override Size MeasureOverride(Size availableSize)
    {
        _frame = _preset is { Rows.Count: > 0 } p ? BuildFrame(p, availableSize) : null;
        return _frame?.Size ?? new Size(0, 0);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_frame is { } f)
        {
            RenderFrame(dc, f);
        }
    }

    private Frame BuildFrame(OverlayPreset p, Size available)
    {
        var look = Look.Resolve(this, p);
        var catalog = _services.Catalog;
        var pad = p.Background.Padding;

        // 値の文字
        var rows = new List<(Piece Label, List<Piece> Values, Piece? Spark)>();
        foreach (var row in p.Rows)
        {
            var label = row.Label.Length > 0 ? row.Label : row.Values.Count > 0 ? RefText.DisplayName(catalog, row.Values[0].Ref) : "";
            var values = new List<Piece>();
            foreach (var v in row.Values)
            {
                values.Add(ValuePiece(v, look));
            }
            Piece? spark = null;
            if (row.Sparkline && p.Layout == OverlayLayout.Vertical && row.Values.Count > 0 && catalog.Resolve(row.Values[0].Ref) is { } sparkKey)
            {
                spark = new Piece(SparkWidth, Spark: sparkKey);
            }
            rows.Add((new Piece(0, look.Text(label, look.LabelFace, look.LabelBrush)), values, spark));
        }

        var lines = new List<Line>();
        if (p.Layout == OverlayLayout.Vertical)
        {
            var labelWidth = Math.Max(LabelMinWidth, rows.Max(r => r.Label.Text!.WidthIncludingTrailingWhitespace));
            foreach (var (label, values, spark) in rows)
            {
                var line = new Line();
                line.Add(label with { Width = labelWidth });
                foreach (var v in values)
                {
                    line.Gap(ItemGap);
                    line.Add(v);
                }
                if (spark is not null)
                {
                    line.Gap(ItemGap);
                    line.Add(spark);
                }
                lines.Add(line);
            }
        }
        else
        {
            var maxWidth = double.IsFinite(available.Width) ? Math.Max(0, available.Width - 2 * pad) : double.PositiveInfinity;
            Line? line = null;
            foreach (var (label, values, _) in rows)
            {
                var segment = new Line();
                segment.Add(label);
                foreach (var v in values)
                {
                    segment.Gap(ItemGap);
                    segment.Add(v);
                }
                var separator = look.Text("・", look.LabelFace, look.LabelBrush);
                var joined = SeparatorGap * 2 + separator.WidthIncludingTrailingWhitespace;
                if (line is not null && line.Width + joined + segment.Width <= maxWidth)
                {
                    line.Gap(SeparatorGap);
                    line.Add(new Piece(0, separator));
                    line.Gap(SeparatorGap);
                    line.Append(segment);
                }
                else
                {
                    line = segment;
                    lines.Add(line);
                }
            }
        }

        // 高さに収まる行まで。収まらなければ最後に「…」(E-41)
        var extra = new List<Line>();
        Line? nameLine = _name is { } n ? Line.Of(new Piece(0, look.Text(n, look.LabelBoldFace, look.LabelBrush))) : null;
        Line? alertLine = _alert is { } a ? Line.Of(new Piece(0, look.Text(a, look.LabelBoldFace, look.DangerBrush))) : null;
        var maxHeight = double.IsFinite(available.Height) ? Math.Max(0, available.Height - 2 * pad) : double.PositiveInfinity;
        var fixedHeight = (nameLine is null ? 0 : nameLine.Height + RowGap) + (alertLine is null ? 0 : alertLine.Height + RowGap);
        if (StackHeight(lines) + fixedHeight > maxHeight)
        {
            var ellipsis = Line.Of(new Piece(0, look.Text("…", look.LabelFace, look.LabelBrush)));
            while (lines.Count > 1 && StackHeight(lines) + RowGap + ellipsis.Height + fixedHeight > maxHeight)
            {
                lines.RemoveAt(lines.Count - 1);
            }
            lines.Add(ellipsis);
        }
        if (nameLine is not null)
        {
            lines.Insert(0, nameLine);
        }
        if (alertLine is not null)
        {
            lines.Add(alertLine);
        }

        var width = lines.Max(l => l.Width) + 2 * pad;
        var height = StackHeight(lines) + 2 * pad;
        return new Frame(new Size(Math.Ceiling(width), Math.Ceiling(height)), lines, look, pad);
    }

    private static double StackHeight(List<Line> lines) => lines.Sum(l => l.Height) + RowGap * Math.Max(0, lines.Count - 1);

    private Piece ValuePiece(OverlayValue v, Look look)
    {
        var catalog = _services.Catalog;
        var key = catalog.Resolve(v.Ref);
        var kind = RefText.KindOf(catalog, v.Ref);
        var shown = key is { } k ? _shown.GetValueOrDefault(k) : null;
        var raw = key is { } k2 ? _raw.GetValueOrDefault(k2) : null;
        var (text, unit) = UnitConvert.Format(kind, shown, v.Unit, v.Decimals);

        var brush = look.ValueBrush;
        var tint = _preset!.Colors;
        if (tint.UseAlertColors && key is { } alertKey)
        {
            // FR-79・D-28: 色の判定は必ず生の値で
            brush = _services.Alerts.LevelFor(alertKey, raw) switch
            {
                AlertLevel.Red => look.DangerBrush,
                AlertLevel.Amber => look.WarnBrush,
                _ => brush,
            };
        }
        var withUnit = v.ShowUnit && unit.Length > 0;
        var ft = look.Text(withUnit ? text + " " + unit : text, look.ValueFace, brush);
        if (withUnit)
        {
            ft.SetFontSize(look.Size * 0.75, text.Length, unit.Length + 1);
            ft.SetForegroundBrush(look.LabelBrush, text.Length, unit.Length + 1);
        }
        return new Piece(0, ft, Glow: look.Hud, Bracket: look.Hud);
    }

    // ---- 描画 ----

    private void RenderFrame(DrawingContext dc, Frame f)
    {
        var look = f.Look;
        if (look.Background is { } bg)
        {
            var r = _preset!.Background.Radius;
            dc.DrawRoundedRectangle(bg, null, new Rect(f.Size), r, r);
        }
        var y = f.Pad;
        foreach (var line in f.Lines)
        {
            var baseline = y + line.Ascent;
            foreach (var (x, piece) in line.Items)
            {
                var left = f.Pad + x;
                if (piece.Text is { } ft)
                {
                    var origin = new Point(left + (piece.Bracket ? BracketPad : 0), baseline - ft.Baseline);
                    DrawText(dc, ft, origin, piece.Glow ? look.GlowPen : null, look.OutlinePen);
                    if (piece.Bracket)
                    {
                        DrawBrackets(dc, look.BracketPen, left, left + piece.Width, origin.Y, origin.Y + ft.Height);
                    }
                }
                else if (piece.Spark is { } key)
                {
                    var rect = new Rect(left, y + (line.Height - SparkHeight) / 2, SparkWidth, SparkHeight);
                    SparkDrawing.Draw(dc, rect, _services.Ring.Snapshot(key, (int)SparkSeconds), SparkSeconds, look.SparkPen);
                }
            }
            y += line.Height + RowGap;
        }
    }

    private static void DrawText(DrawingContext dc, FormattedText ft, Point origin, Pen? glow, Pen? outline)
    {
        if (glow is not null || outline is not null)
        {
            var geometry = ft.BuildGeometry(origin);
            if (glow is not null)
            {
                dc.DrawGeometry(null, glow, geometry);
            }
            if (outline is not null)
            {
                // 文字の形の輪郭を太さの倍で描き、上に文字を重ねる(外側に指定の太さだけ出る)
                dc.DrawGeometry(null, outline, geometry);
            }
        }
        dc.DrawText(ft, origin);
    }

    private static void DrawBrackets(DrawingContext dc, Pen pen, double left, double right, double top, double bottom)
    {
        var half = pen.Thickness / 2;
        var tick = 4.0;
        var l = left + half;
        var r = right - half;
        dc.DrawLine(pen, new Point(l, top), new Point(l, bottom));
        dc.DrawLine(pen, new Point(l, top + half), new Point(l + tick, top + half));
        dc.DrawLine(pen, new Point(l, bottom - half), new Point(l + tick, bottom - half));
        dc.DrawLine(pen, new Point(r, top), new Point(r, bottom));
        dc.DrawLine(pen, new Point(r, top + half), new Point(r - tick, top + half));
        dc.DrawLine(pen, new Point(r, bottom - half), new Point(r - tick, bottom - half));
    }

    // ---- 型 ----

    /// <summary>行の部品。Text か Spark のどちらか(どちらも無ければ空き)。</summary>
    private sealed record Piece(double Width, FormattedText? Text = null, bool Glow = false, bool Bracket = false, SensorKey? Spark = null)
    {
        public double ActualWidth => Math.Max(Width, (Text?.WidthIncludingTrailingWhitespace ?? 0) + (Bracket ? 2 * BracketPad : 0));
    }

    /// <summary>1行。部品を左から並べ、文字は基線をそろえる。</summary>
    private sealed class Line
    {
        public List<(double X, Piece Piece)> Items { get; } = [];
        public double Width { get; private set; }
        public double Ascent { get; private set; }
        private double _descent;
        private double _minHeight;

        public double Height => Math.Max(Ascent + _descent, _minHeight);

        public static Line Of(Piece piece)
        {
            var line = new Line();
            line.Add(piece);
            return line;
        }

        public void Gap(double width) => Width += width;

        public void Add(Piece piece)
        {
            var sized = piece with { Width = piece.ActualWidth };
            Items.Add((Width, sized));
            Width += sized.Width;
            if (sized.Text is { } ft)
            {
                Ascent = Math.Max(Ascent, ft.Baseline);
                _descent = Math.Max(_descent, ft.Height - ft.Baseline);
            }
            if (sized.Spark is not null)
            {
                _minHeight = Math.Max(_minHeight, SparkHeight);
            }
        }

        public void Append(Line other)
        {
            var start = Width;
            foreach (var (x, piece) in other.Items)
            {
                Items.Add((start + x, piece));
            }
            Width = start + other.Width;
            Ascent = Math.Max(Ascent, other.Ascent);
            _descent = Math.Max(_descent, other._descent);
            _minHeight = Math.Max(_minHeight, other._minHeight);
        }
    }

    private sealed record Frame(Size Size, List<Line> Lines, Look Look, double Pad);

    /// <summary>トークンとプリセットから決めた描き方。トークンはこの要素から引く(個別のスキンが効くように)。</summary>
    private sealed record Look(
        double Size, double PixelsPerDip, bool Hud,
        Typeface LabelFace, Typeface LabelBoldFace, Typeface ValueFace,
        Brush LabelBrush, Brush ValueBrush, Brush WarnBrush, Brush DangerBrush, Brush? Background,
        Pen? OutlinePen, Pen GlowPen, Pen BracketPen, Pen SparkPen)
    {
        public FormattedText Text(string text, Typeface face, Brush brush) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, Size, brush, PixelsPerDip);

        public static Look Resolve(OverlayView v, OverlayPreset p)
        {
            Brush B(string key) => v.TryFindResource(key) as Brush ?? Fallback(v);
            var hc = v.TryFindResource("Skin.IsHighContrast") is true;
            var hud = v.TryFindResource("Skin.Id") is SkinId.Hud;
            var scale = v.TryFindResource("Type.Scale") is double s ? s : 1.0;
            var size = (hc ? Math.Max(p.Font.Size, 14) : p.Font.Size) * scale;

            var body = v.TryFindResource("Font.Body") as FontFamily ?? new FontFamily("Yu Gothic UI");
            var number = v.TryFindResource("Font.Number") as FontFamily ?? body;
            var mono = v.TryFindResource("Font.Mono") as FontFamily ?? body;
            var numberWeight = v.TryFindResource("Font.NumberWeight") is FontWeight w ? w : FontWeights.Normal;
            var numberStretch = v.TryFindResource("Font.NumberStretch") is FontStretch st ? st : FontStretches.Normal;
            var (labelFace, valueFace) = p.Font.Family switch
            {
                OverlayFontFamily.Mono => (new Typeface(mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                    new Typeface(mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal)),
                OverlayFontFamily.Bold => (new Typeface(body, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    new Typeface(number, FontStyles.Normal, FontWeights.Bold, numberStretch)),
                _ => (new Typeface(body, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                    new Typeface(number, FontStyles.Normal, numberWeight, numberStretch)),
            };
            var labelBold = new Typeface(labelFace.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

            var tint = p.Colors;
            var labelBrush = v.Custom(tint.Label, 1) ?? B("Brush.Sub");
            var valueBrush = v.Custom(tint.Value, 1) ?? B("Brush.Text");

            // 地: HUD で色が「スキンの色」なら透明(FR-72)。それ以外はスキンの地の色か選んだ色を、指定の不透明度で
            Brush? background = p.Background.Color is { } chosen ? v.Custom(chosen, p.Background.Opacity)
                : hud ? null
                : v.TryFindResource("Color.Bg") is Color bgColor ? Frozen(new SolidColorBrush(bgColor) { Opacity = p.Background.Opacity })
                : null;
            if (background is SolidColorBrush { Opacity: <= 0 })
            {
                background = null;
            }

            var outlineWidth = p.Font.Outline switch { OverlayOutline.Thin => 1.0, OverlayOutline.Thick => 2.0, _ => 0.0 };
            if (hc && outlineWidth > 0)
            {
                outlineWidth = Math.Max(outlineWidth, 2);
            }
            Pen? outline = outlineWidth > 0
                ? FrozenPen(B(p.Font.OutlineColor == OutlineColor.White ? "Brush.Shine" : "Brush.Shade"), outlineWidth * 2)
                : null;
            var glowOpacity = v.TryFindResource("Skin.NumberGlow") is double g && g > 0 ? g : 0.2;
            var glow = FrozenPen(Frozen(new SolidColorBrush(v.TryFindResource("Color.Temp") is Color temp ? temp : default) { Opacity = glowOpacity }), 4);
            var bracket = FrozenPen(B("Brush.Accent"), 2);
            var spark = SparkDrawing.MakePen(valueBrush, hc ? 2 : 1.5);

            return new Look(size, VisualTreeHelper.GetDpi(v).PixelsPerDip, hud, labelFace, labelBold, valueFace,
                labelBrush, valueBrush, B("Brush.Warn"), B("Brush.Danger"), background, outline, glow, bracket, spark);
        }

        private static Brush Fallback(OverlayView v) => v.TryFindResource("Brush.Transparent") as Brush ?? new SolidColorBrush();

        private static Pen FrozenPen(Brush brush, double thickness)
        {
            var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            return pen;
        }
    }

    private static Brush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>利用者が選んだ色(#RRGGBB)のブラシ。読めなければ null(スキンの色を使う)。</summary>
    private Brush? Custom(string? hex, double opacity)
    {
        if (string.IsNullOrEmpty(hex))
        {
            return null;
        }
        var cacheKey = string.Create(CultureInfo.InvariantCulture, $"{hex}/{opacity:0.###}");
        if (_customBrushes.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = Frozen(new SolidColorBrush(color) { Opacity = opacity });
            _customBrushes[cacheKey] = brush;
            return brush;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
