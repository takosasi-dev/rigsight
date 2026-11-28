// 設定のページの「オーバーレイ」の分類の中身(仕様書 6.11・9.17、画面設計書 7.7)。左にプレビュー、右に全項目と行の編集、上にプリセット。
// プレビューは本物と同じ OverlayView を壁紙の色の上に置き、変更がすぐ映る(本体のスキンは変えない)。
// 変更は操作のたびに保存する(つまみと文字の入力は少しまとめる)。自分の保存の知らせでは編集の部品を組み直さない。
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using RigSight.App.Pages.Settings.Overlay;
using RigSight.App.Services;
using RigSight.App.Themes;
using RigSight.App.Windows;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings;

public sealed class OverlaySettingsView : UserControl
{
    public const double PreviewWidth = 440, PreviewHeight = 260, NarrowWidth = 900;

    private readonly AppServices _services;
    private readonly Grid _body = new();
    private readonly WrapPanel _presetBar = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _presetError = SettingsUi.Error();
    private readonly Border _previewFrame;
    private readonly OverlayView _preview;
    private readonly StackPanel _editorColumn = new();
    private readonly StackPanel _editor = new();
    private readonly TextBlock _error = SettingsUi.Error();
    private readonly DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private ComboBox? _presetCombo;
    private TextBox? _nameBox;
    private List<RefChoice> _choices = [];
    private bool _committing;
    private bool _suppress;

    public OverlaySettingsView(AppServices services)
    {
        _services = services;
        AutomationProperties.SetAutomationId(this, "Settings.Overlay");
        _saveSoon.Tick += (_, _) => Save();

        _preview = new OverlayView(services);
        _previewFrame = new Border { Width = PreviewWidth, Height = PreviewHeight, ClipToBounds = true, Child = new Grid { Children = { _preview } } };
        _previewFrame.SetResourceReference(Border.BackgroundProperty, "Brush.Preview.Wall");
        AutomationProperties.SetAutomationId(_previewFrame, "Settings.Overlay.Preview");
        AutomationProperties.SetName(_previewFrame, "オーバーレイのプレビュー");
        var previewColumn = new StackPanel { Children = { SettingsUi.Text("プレビュー", "Style.Text.Caption"), _previewFrame } };
        previewColumn.Children[0].SetValue(MarginProperty, new Thickness(0, 0, 0, 4));

        _editorColumn.Children.Add(_editor);
        _editorColumn.Children.Add(_error);
        _body.Children.Add(previewColumn);
        _body.Children.Add(_editorColumn);
        Arrange(narrow: false);

        Content = new StackPanel { Children = { _presetBar, _presetError, _body } };
        Rebuild();

        SizeChanged += (_, e) => Arrange(e.NewSize.Width < NarrowWidth);
        Loaded += (_, _) =>
        {
            // 外れている間に設定が替わっていることがある(ホットキーでの切り替え・読み直し)
            Rebuild();
            _services.SettingsChanged += OnSettingsChanged;
            _services.CatalogChanged += OnSettingsChanged;
            _services.UiSample += _preview.OnSample;
        };
        Unloaded += (_, _) =>
        {
            if (_saveSoon.IsEnabled)
            {
                Save();
            }
            _services.SettingsChanged -= OnSettingsChanged;
            _services.CatalogChanged -= OnSettingsChanged;
            _services.UiSample -= _preview.OnSample;
        };
    }

    private OverlaySettings Overlay => _services.Settings.Overlay;

    private OverlayPreset Preset => Overlay.Presets[Math.Clamp(Overlay.ActivePreset, 0, Overlay.Presets.Count - 1)];

    /// <summary>幅が狭いときはプレビューを上、項目を下に回す。</summary>
    private void Arrange(bool narrow)
    {
        _body.ColumnDefinitions.Clear();
        _body.RowDefinitions.Clear();
        var preview = (FrameworkElement)_body.Children[0];
        if (narrow)
        {
            _body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(_editorColumn, 0);
            Grid.SetRow(_editorColumn, 1);
            _editorColumn.Margin = new Thickness(0, 16, 0, 0);
            preview.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            _body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(_editorColumn, 1);
            Grid.SetRow(_editorColumn, 0);
            _editorColumn.Margin = new Thickness(24, 0, 0, 0);
        }
    }

    private void OnSettingsChanged()
    {
        if (!_committing)
        {
            Rebuild();
        }
    }

    private void Rebuild(string? focusId = null)
    {
        _choices = SettingsUi.RefChoices(_services);
        BuildPresetBar();
        BuildEditor();
        UpdatePreview();
        FocusLater(focusId);
    }

    /// <summary>組み直した後に、その名前(AutomationId)の部品へフォーカスを戻す。</summary>
    private void FocusLater(string? automationId)
    {
        if (automationId is null)
        {
            return;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (FindById(this, automationId) is { } target)
            {
                target.Focus();
            }
        });
    }

    private static UIElement? FindById(DependencyObject root, string automationId)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is UIElement e && AutomationProperties.GetAutomationId(e) == automationId)
            {
                return e;
            }
            if (FindById(child, automationId) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    // ---- 保存とプレビュー ----

    /// <summary>何かを変えた。プレビューを更新し、保存する(soon ならまとめて少し後に)。</summary>
    private void Edited(bool rebuild = false, bool soon = false, string? focusId = null)
    {
        UpdatePreview();
        if (rebuild)
        {
            BuildEditor();
            FocusLater(focusId);
        }
        if (soon)
        {
            _saveSoon.Stop();
            _saveSoon.Start();
        }
        else
        {
            Save();
        }
    }

    private void Save()
    {
        _saveSoon.Stop();
        if (!SettingsValidator.IsPresetValid(Preset))
        {
            SettingsUi.Show(_error, "範囲の外の値があるため保存していません");
            return;
        }
        _committing = true;
        bool ok;
        try
        {
            ok = _services.Commit();
        }
        finally
        {
            _committing = false;
        }
        if (ok)
        {
            SettingsUi.Show(_error, null);
            return;
        }
        var message = _services.LastSaveError;
        _services.ReloadSettings();
        Rebuild();
        SettingsUi.Show(_error, message);
    }

    private void UpdatePreview()
    {
        var preset = Preset;
        _preview.SetPreset(preset);
        // ずれはモニタの幅に対する割合でプレビューに縮めて当てる(文字の大きさはそのまま)
        var work = Monitors.Find(preset.MonitorDeviceName).WorkPx;
        var monitorWidthDip = work.Width / Monitors.PrimaryScale();
        var shrink = monitorWidthDip > 0 ? Math.Min(1, PreviewWidth / monitorWidthDip) : 1;
        var (h, v) = OverlayWindow.Alignment(preset.Position);
        var ox = h == HorizontalAlignment.Center ? 0 : preset.OffsetX * shrink;
        var oy = preset.OffsetY * shrink;
        _preview.HorizontalAlignment = h;
        _preview.VerticalAlignment = v;
        _preview.Margin = new Thickness(ox, oy, ox, oy);
    }

    // ---- プリセット ----

    private void BuildPresetBar()
    {
        _presetBar.Children.Clear();
        SettingsUi.Show(_presetError, null);
        var label = SettingsUi.Text("プリセット");
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 0, 8, 0);
        _presetBar.Children.Add(label);

        _presetCombo = new ComboBox { MinWidth = 160, MinHeight = 28, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(_presetCombo, "プリセット");
        AutomationProperties.SetAutomationId(_presetCombo, "Settings.Overlay.Preset");
        RefreshPresetNames();
        _presetCombo.SelectionChanged += (_, _) =>
        {
            if (_suppress || _presetCombo.SelectedIndex < 0 || _presetCombo.SelectedIndex == Overlay.ActivePreset)
            {
                return;
            }
            // 帯は組み直さない(キーボードで選んでいる途中のフォーカスを残す)
            Overlay.ActivePreset = _presetCombo.SelectedIndex;
            Save();
            SetNameBox(Preset.Name);
            BuildEditor();
            UpdatePreview();
        };
        _presetBar.Children.Add(_presetCombo);

        var add = SettingsUi.Button("プリセットを足す", AddPreset);
        add.IsEnabled = SettingsValidator.CanAddPreset(Overlay.Presets.Count);
        AutomationProperties.SetAutomationId(add, "Settings.Overlay.AddPreset");
        _presetBar.Children.Add(add);

        var nameLabel = SettingsUi.Text("名前");
        nameLabel.VerticalAlignment = VerticalAlignment.Center;
        nameLabel.Margin = new Thickness(16, 0, 8, 0);
        _presetBar.Children.Add(nameLabel);
        var name = new TextBox { Text = Preset.Name, MaxLength = SettingsValidator.MaxPresetNameLength, Width = 180, MinHeight = 28, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(name, "プリセットの名前");
        AutomationProperties.SetAutomationId(name, "Settings.Overlay.PresetName");
        _nameBox = name;
        name.TextChanged += (_, _) =>
        {
            if (_suppress)
            {
                return;
            }
            if (!SettingsValidator.IsPresetNameValid(name.Text))
            {
                SettingsUi.Show(_presetError, $"名前は 1〜{SettingsValidator.MaxPresetNameLength} 文字で入れてください");
                return;
            }
            SettingsUi.Show(_presetError, null);
            Preset.Name = name.Text;
            RefreshPresetNames();
            Edited(soon: true);
        };
        _presetBar.Children.Add(name);

        var delete = SettingsUi.Button("このプリセットを消す", DeletePreset);
        AutomationProperties.SetAutomationId(delete, "Settings.Overlay.DeletePreset");
        _presetBar.Children.Add(delete);
    }

    private void SetNameBox(string text)
    {
        if (_nameBox is null)
        {
            return;
        }
        _suppress = true;
        _nameBox.Text = text;
        _suppress = false;
        SettingsUi.Show(_presetError, null);
    }

    private void RefreshPresetNames()
    {
        if (_presetCombo is null)
        {
            return;
        }
        _suppress = true;
        _presetCombo.ItemsSource = Overlay.Presets.Select(p => p.Name).ToList();
        _presetCombo.SelectedIndex = Math.Clamp(Overlay.ActivePreset, 0, Overlay.Presets.Count - 1);
        _suppress = false;
    }

    private void AddPreset()
    {
        if (!SettingsValidator.CanAddPreset(Overlay.Presets.Count))
        {
            return;
        }
        var preset = SettingsDefaults.Preset();
        var n = Overlay.Presets.Count + 1;
        while (Overlay.Presets.Any(p => p.Name == $"プリセット {n}"))
        {
            n++;
        }
        preset.Name = $"プリセット {n}";
        Overlay.Presets.Add(preset);
        Overlay.ActivePreset = Overlay.Presets.Count - 1;
        Save();
        Rebuild("Settings.Overlay.PresetName");
    }

    private void DeletePreset()
    {
        if (!SettingsValidator.CanDeletePreset(Overlay.Presets.Count))
        {
            SettingsUi.Show(_presetError, "最後の1つは消せません");
            return;
        }
        var preset = Preset;
        if (!Dialogs.Confirm(Window.GetWindow(this), $"プリセット「{preset.Name}」を消します。消しますか?", "消す"))
        {
            return;
        }
        Overlay.Presets.Remove(preset);
        Overlay.ActivePreset = Math.Clamp(Overlay.ActivePreset, 0, Overlay.Presets.Count - 1);
        Save();
        Rebuild("Settings.Overlay.Preset");
    }

    // ---- 項目 ----

    private void BuildEditor()
    {
        _editor.Children.Clear();
        var p = Preset;

        var look = SettingsUi.Section(_editor, "見た目");
        var skins = new List<RefChoice> { new(OverlayPreset.SameAsApp, "本体と同じ") };
        skins.AddRange(Enum.GetValues<SkinId>().Select(id => new RefChoice(id.ToString(), SkinPalettes.DisplayName(id))));
        SettingsUi.Field(look, "スキン", SettingsUi.Combo(skins, skins.FirstOrDefault(s => s.Ref == p.Skin) ?? skins[0], c =>
        {
            p.Skin = c.Ref;
            Edited();
        }, 220), "Settings.Overlay.Skin");
        SettingsUi.Field(look, "並べ方", SettingsUi.Chips<OverlayLayout>(
            [(OverlayLayout.Vertical, "縦に並べる"), (OverlayLayout.Horizontal, "横一列")], p.Layout, v =>
            {
                p.Layout = v;
                Edited();
            }), "Settings.Overlay.Layout");

        var place = SettingsUi.Section(_editor, "位置");
        SettingsUi.Field(place, "基準の位置", SettingsUi.Chips<OverlayPosition>(
            [
                (OverlayPosition.TopLeft, "左上"), (OverlayPosition.TopCenter, "上中央"), (OverlayPosition.TopRight, "右上"),
                (OverlayPosition.BottomLeft, "左下"), (OverlayPosition.BottomCenter, "下中央"), (OverlayPosition.BottomRight, "右下"),
            ], p.Position, v =>
            {
                p.Position = v;
                Edited();
            }), "Settings.Overlay.Position");
        SettingsUi.Field(place, "横のずれ", SettingsUi.Slider("横のずれ", 0, 500, p.OffsetX, "px", v => { p.OffsetX = v; Edited(soon: true); }), "Settings.Overlay.OffsetX");
        SettingsUi.Field(place, "縦のずれ", SettingsUi.Slider("縦のずれ", 0, 500, p.OffsetY, "px", v => { p.OffsetY = v; Edited(soon: true); }), "Settings.Overlay.OffsetY");
        var monitors = MonitorChoices(p.MonitorDeviceName);
        SettingsUi.Field(place, "出すモニタ", SettingsUi.Combo(monitors, monitors.First(m => m.Ref == (p.MonitorDeviceName ?? "")), c =>
        {
            p.MonitorDeviceName = c.Ref.Length == 0 ? null : c.Ref;
            Edited();
        }, 260), "Settings.Overlay.Monitor");

        var font = SettingsUi.Section(_editor, "文字");
        SettingsUi.Field(font, "大きさ", SettingsUi.Slider("大きさ", 12, 40, p.Font.Size, "px", v => { p.Font.Size = v; Edited(soon: true); }), "Settings.Overlay.FontSize");
        SettingsUi.Field(font, "書体", SettingsUi.Chips<OverlayFontFamily>(
            [(OverlayFontFamily.Skin, "スキンの書体"), (OverlayFontFamily.Mono, "等幅"), (OverlayFontFamily.Bold, "太字")], p.Font.Family, v =>
            {
                p.Font.Family = v;
                Edited();
            }), "Settings.Overlay.FontFamily");
        SettingsUi.Field(font, "縁取り", SettingsUi.Chips<OverlayOutline>(
            [(OverlayOutline.None, "なし"), (OverlayOutline.Thin, "細い(1 px)"), (OverlayOutline.Thick, "太い(2 px)")], p.Font.Outline, v =>
            {
                p.Font.Outline = v;
                Edited();
            }), "Settings.Overlay.Outline");
        SettingsUi.Field(font, "縁取りの色", SettingsUi.Chips<OutlineColor>(
            [(OutlineColor.Black, "黒"), (OutlineColor.White, "白")], p.Font.OutlineColor, v =>
            {
                p.Font.OutlineColor = v;
                Edited();
            }), "Settings.Overlay.OutlineColor");

        var bg = SettingsUi.Section(_editor, "背景");
        SettingsUi.Field(bg, "色", SettingsUi.Color(this, p.Background.Color, "Color.Bg", c => { p.Background.Color = c; Edited(soon: true); }), "Settings.Overlay.BackgroundColor");
        SettingsUi.Field(bg, "不透明度", SettingsUi.Slider("不透明度", 0, 80, Percent(p.Background.Opacity), "%", v => { p.Background.Opacity = v / 100.0; Edited(soon: true); }), "Settings.Overlay.BackgroundOpacity");
        SettingsUi.Field(bg, "角丸", SettingsUi.Slider("角丸", 0, 12, p.Background.Radius, "px", v => { p.Background.Radius = v; Edited(soon: true); }), "Settings.Overlay.Radius");
        SettingsUi.Field(bg, "内側の余白", SettingsUi.Slider("内側の余白", 0, 24, p.Background.Padding, "px", v => { p.Background.Padding = v; Edited(soon: true); }), "Settings.Overlay.Padding");
        SettingsUi.Field(bg, "全体の不透明度", SettingsUi.Slider("全体の不透明度", 20, 100, Percent(p.Opacity), "%", v => { p.Opacity = v / 100.0; Edited(soon: true); }), "Settings.Overlay.Opacity");

        var colors = SettingsUi.Section(_editor, "色");
        // 設定の欄の名前が検査の「色の名前」と重なるので、変数に受けてから触る
        var tint = p.Colors;
        SettingsUi.Field(colors, "ラベルの色", SettingsUi.Color(this, tint.Label, "Color.Sub", c => { tint.Label = c; Edited(soon: true); }), "Settings.Overlay.LabelColor");
        SettingsUi.Field(colors, "値の色", SettingsUi.Color(this, tint.Value, "Color.Text", c => { tint.Value = c; Edited(soon: true); }), "Settings.Overlay.ValueColor");
        var alertColors = SettingsUi.Switch("アラートの色を使う", tint.UseAlertColors, on => { tint.UseAlertColors = on; Edited(); });
        AutomationProperties.SetAutomationId(alertColors, "Settings.Overlay.UseAlertColors");
        alertColors.Margin = new Thickness(0, 4, 0, 4);
        colors.Children.Add(alertColors);

        var update = SettingsUi.Section(_editor, "更新");
        SettingsUi.Field(update, "値をならす", SettingsUi.Chips<OverlaySmoothing>(
            [(OverlaySmoothing.None, "なし"), (OverlaySmoothing.Avg2s, "直近 2 秒"), (OverlaySmoothing.Avg5s, "直近 5 秒")], p.Smoothing, v =>
            {
                p.Smoothing = v;
                Edited();
            }), "Settings.Overlay.Smoothing");
        SettingsUi.Field(update, "更新の間隔", SettingsUi.Chips<OverlayRefresh>(
            [(OverlayRefresh.EverySample, "取得ごと"), (OverlayRefresh.Every2, "2 回に 1 回"), (OverlayRefresh.Every4, "4 回に 1 回")], p.Refresh, v =>
            {
                p.Refresh = v;
                Edited();
            }), "Settings.Overlay.Refresh");

        var rows = SettingsUi.Section(_editor, "行");
        rows.Children.Add(SettingsUi.Text($"{OverlayPreset.MaxRows} 行まで。1行に値を {OverlayPreset.MaxValuesPerRow} 個まで。行が 0 行のプリセットは出せません。", "Style.Text.Caption"));
        for (var i = 0; i < p.Rows.Count; i++)
        {
            rows.Children.Add(RowEditor(p, i));
        }
        if (p.Rows.Count < OverlayPreset.MaxRows)
        {
            var addRow = SettingsUi.Button("行を足す", () =>
            {
                p.Rows.Add(new OverlayRow { Values = [NewValue()] });
                Edited(rebuild: true, focusId: p.Rows.Count < OverlayPreset.MaxRows ? "Settings.Overlay.AddRow" : $"Settings.Overlay.Row{p.Rows.Count}.Label");
            });
            addRow.HorizontalAlignment = HorizontalAlignment.Left;
            addRow.Margin = new Thickness(0, 8, 0, 0);
            AutomationProperties.SetAutomationId(addRow, "Settings.Overlay.AddRow");
            rows.Children.Add(addRow);
        }
    }

    private static int Percent(double v) => (int)Math.Round(v * 100);

    private OverlayValue NewValue() => new() { Ref = RoleIds.CpuTemperature, Unit = UnitConvert.Auto, Decimals = 1 };

    private Border RowEditor(OverlayPreset p, int index)
    {
        var row = p.Rows[index];
        var panel = new StackPanel();
        var card = new Border { Child = panel, Padding = new Thickness(12), Margin = new Thickness(0, 8, 0, 0) };
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.Stroke");
        card.SetResourceReference(Border.BorderThicknessProperty, "Border.Line");
        card.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        AutomationProperties.SetAutomationId(card, $"Settings.Overlay.Row{index + 1}");

        var title = $"行 {index + 1}";
        var header = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var id = $"Settings.Overlay.Row{index + 1}";
        var up = SettingsUi.Icon("Icon.Up", $"{title}を上へ", () => MoveRow(p, index, -1));
        AutomationProperties.SetAutomationId(up, id + ".Up");
        up.IsEnabled = index > 0;
        var down = SettingsUi.Icon("Icon.Down", $"{title}を下へ", () => MoveRow(p, index, 1));
        AutomationProperties.SetAutomationId(down, id + ".Down");
        down.IsEnabled = index < p.Rows.Count - 1;
        var remove = SettingsUi.Icon("Icon.Trash", $"{title}を消す", () =>
        {
            p.Rows.RemoveAt(index);
            Edited(rebuild: true, focusId: "Settings.Overlay.AddRow");
        });
        AutomationProperties.SetAutomationId(remove, id + ".Remove");
        buttons.Children.Add(up);
        buttons.Children.Add(down);
        buttons.Children.Add(remove);
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        var heading = SettingsUi.Text(title);
        heading.FontWeight = FontWeights.Bold;
        heading.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(heading);
        panel.Children.Add(header);

        var label = new TextBox { Text = row.Label, MaxLength = SettingsValidator.MaxRowLabelLength, Width = 160, MinHeight = 28, VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        label.TextChanged += (_, _) =>
        {
            row.Label = label.Text;
            Edited(soon: true);
        };
        var labelField = SettingsUi.Field(panel, "ラベル", label);
        AutomationProperties.SetName(label, $"{title}のラベル");
        AutomationProperties.SetAutomationId(label, id + ".Label");
        panel.Children.Add(SettingsUi.Text("空なら最初の値の表示名を出します", "Style.Text.Caption"));

        for (var j = 0; j < row.Values.Count; j++)
        {
            panel.Children.Add(ValueEditor(row, j, title, id));
        }
        if (row.Values.Count < OverlayPreset.MaxValuesPerRow)
        {
            var addValue = SettingsUi.Button("値を足す", () =>
            {
                row.Values.Add(NewValue());
                Edited(rebuild: true, focusId: $"{id}.Value{row.Values.Count}.Ref");
            });
            AutomationProperties.SetAutomationId(addValue, id + ".AddValue");
            addValue.HorizontalAlignment = HorizontalAlignment.Left;
            addValue.Margin = new Thickness(0, 4, 0, 4);
            panel.Children.Add(addValue);
        }

        var spark = SettingsUi.Switch("小さい折れ線(直近 30 秒。横一列では出ません)", row.Sparkline, on =>
        {
            row.Sparkline = on;
            Edited();
        });
        spark.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetName(spark, $"{title}の小さい折れ線");
        panel.Children.Add(spark);
        _ = labelField;
        return card;
    }

    private Grid ValueEditor(OverlayRow row, int index, string rowTitle, string rowId)
    {
        var value = row.Values[index];
        var name = $"{rowTitle}の値 {index + 1}";
        // 1段目に値の選択、2段目に単位・桁・単位の文字・消す
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 4) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var valueId = $"{rowId}.Value{index + 1}";
        ComboBox? unitBox = null;
        var refCombo = SettingsUi.Combo(_choices, SettingsUi.Find(_choices, value.Ref), c =>
        {
            value.Ref = c.Ref;
            var choices = UnitChoices(value.Ref);
            if (!SettingsValidator.IsUnitAllowed(value.Ref, value.Unit) || !choices.Any(u => u.Ref == value.Unit))
            {
                value.Unit = UnitConvert.Auto;
            }
            // 単位の選択肢だけを差し替える(値の選択の部品は残し、キーボードで選び続けられるようにする)
            if (unitBox is not null)
            {
                unitBox.ItemsSource = choices;
                unitBox.SelectedItem = choices.First(u => u.Ref == value.Unit);
            }
            Edited();
        });
        AutomationProperties.SetAutomationId(refCombo, valueId + ".Ref");
        refCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        refCombo.Margin = new Thickness(0, 0, 0, 4);
        AutomationProperties.SetName(refCombo, name);

        var units = UnitChoices(value.Ref);
        var unitCombo = SettingsUi.Combo(units, units.FirstOrDefault(u => u.Ref == value.Unit) ?? units[0], c =>
        {
            value.Unit = c.Ref;
            Edited();
        }, 110);
        unitCombo.Margin = new Thickness(0, 0, 8, 0);
        unitBox = unitCombo;
        AutomationProperties.SetName(unitCombo, $"{name}の単位");

        var decimals = Enumerable.Range(0, SettingsValidator.MaxDecimals + 1)
            .Select(d => new RefChoice(d.ToString(CultureInfo.InvariantCulture), $"{d} 桁")).ToList();
        var decimalCombo = SettingsUi.Combo(decimals, decimals[Math.Clamp(value.Decimals, 0, SettingsValidator.MaxDecimals)], c =>
        {
            value.Decimals = int.Parse(c.Ref, CultureInfo.InvariantCulture);
            Edited();
        }, 80);
        decimalCombo.Margin = new Thickness(0, 0, 8, 0);
        AutomationProperties.SetName(decimalCombo, $"{name}の桁");

        var showUnit = SettingsUi.Switch("単位", value.ShowUnit, on =>
        {
            value.ShowUnit = on;
            Edited();
        });
        showUnit.Margin = new Thickness(0, 0, 8, 0);
        AutomationProperties.SetName(showUnit, $"{name}の単位の文字を出す");

        var remove = SettingsUi.Icon("Icon.Trash", $"{name}を消す", () =>
        {
            row.Values.RemoveAt(index);
            Edited(rebuild: true, focusId: rowId + ".AddValue");
        });
        AutomationProperties.SetAutomationId(remove, valueId + ".Remove");
        remove.IsEnabled = row.Values.Count > 1;

        var tools = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(remove, Dock.Right);
        tools.Children.Add(remove);
        foreach (var cell in new UIElement[] { unitCombo, decimalCombo, showUnit })
        {
            tools.Children.Add(cell);
        }
        Grid.SetRow(tools, 1);
        grid.Children.Add(refCombo);
        grid.Children.Add(tools);
        return grid;
    }

    /// <summary>その値で選べる単位(9.17)。Auto は 9.3 の単位を添えて出す。</summary>
    private List<RefChoice> UnitChoices(string valueRef)
    {
        var kind = RefText.KindOf(_services.Catalog, valueRef);
        return [.. UnitConvert.UnitsFor(kind).Select(u => u == UnitConvert.Auto
            ? new RefChoice(u, ValueFormat.Unit(kind) is { Length: > 0 } auto ? $"自動({auto})" : "自動")
            : new RefChoice(u, u))];
    }

    private void MoveRow(OverlayPreset p, int index, int delta)
    {
        var to = index + delta;
        if (to < 0 || to >= p.Rows.Count)
        {
            return;
        }
        (p.Rows[index], p.Rows[to]) = (p.Rows[to], p.Rows[index]);
        var button = delta < 0 ? (to > 0 ? "Up" : "Down") : (to < p.Rows.Count - 1 ? "Down" : "Up");
        Edited(rebuild: true, focusId: $"Settings.Overlay.Row{to + 1}.{button}");
    }

    private static List<RefChoice> MonitorChoices(string? current)
    {
        var list = new List<RefChoice> { new("", "主モニタ(既定)") };
        foreach (var m in Monitors.All())
        {
            var size = string.Create(CultureInfo.InvariantCulture, $"{m.BoundsPx.Width:0}×{m.BoundsPx.Height:0}");
            list.Add(new RefChoice(m.DeviceName, $"{ShortName(m.DeviceName)}({size}{(m.IsPrimary ? "・主" : "")})"));
        }
        if (current is not null && list.All(c => c.Ref != current))
        {
            // 外されているモニタ: 設定は消さず、戻したときにそこへ出す(E-40)
            list.Add(new RefChoice(current, $"{ShortName(current)}(外されています。今は主モニタに出します)"));
        }
        return list;
    }

    private static string ShortName(string deviceName) => deviceName.TrimStart('\\', '.');
}
