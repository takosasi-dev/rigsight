// 担当 E の見本の場面: 部品のスタイルの一覧(gallery-controls)と、値の表示部品の一覧(gallery-values)。
// 通常・無効・選択中を並べる。ポップアップの中身(メニュー・ツールチップ・選択の項目・カレンダー)は、その場に直に置いて撮る。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using RigSight.App.Controls;
using RigSight.App.Themes;

namespace RigSight.Shots;

public static partial class Scenes
{
    static partial void AddGallery(List<Scene> list)
    {
        list.Add(new Scene("gallery-controls", 1280, 1400, "全部のスタイルの部品(通常・無効・選択中)", BuildControls));
        list.Add(new Scene("gallery-values", 1280, 760, "値の表示部品(温度・使用率・範囲なし × Large)とスパークライン・縁取りの文字", BuildValues)
        {
            AfterLayout = _ => FeedRising(),
        });
    }

    // ---- 小さな組み立ての道具 ----

    private static T Styled<T>(T e, string key) where T : FrameworkElement
    {
        e.SetResourceReference(FrameworkElement.StyleProperty, key);
        return e;
    }

    private static TextBlock Txt(string text, string style = "Style.Text.Body") => Styled(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }, style);

    private static T Disabled<T>(T e) where T : UIElement
    {
        e.IsEnabled = false;
        return e;
    }

    private static T Gap<T>(T e, double right = 12, double bottom = 12) where T : FrameworkElement
    {
        e.Margin = new Thickness(0, 0, right, bottom);
        return e;
    }

    private static Path Icon(string key, string? ancestor = "Button")
    {
        var path = new Path
        {
            Data = (Geometry)Application.Current.FindResource(key),
            Width = 24,
            Height = 24,
            Stretch = Stretch.None,
            StrokeThickness = 1.6,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            LayoutTransform = new ScaleTransform(0.75, 0.75),
        };
        if (ancestor is not null)
        {
            path.SetBinding(Shape.StrokeProperty, new Binding("Foreground")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1),
            });
        }
        return path;
    }

    /// <summary>タイトルバーのアイコン(12 x 12 の座標。MainWindow と同じ置き方)。</summary>
    private static Path WindowIcon(string key)
    {
        var path = Icon(key);
        path.Width = 12;
        path.Height = 12;
        path.StrokeThickness = 1;
        path.LayoutTransform = Transform.Identity;
        return path;
    }

    private static StackPanel Row(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items)
        {
            if (i is FrameworkElement fe && fe.Margin == default)
            {
                fe.Margin = new Thickness(0, 0, 12, 0);
            }
            p.Children.Add(i);
        }
        p.Margin = new Thickness(0, 0, 0, 12);
        return p;
    }

    private static StackPanel Section(string title, params UIElement[] rows)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 20) };
        p.Children.Add(Gap(Txt(title, "Style.Text.Heading"), 0, 8));
        foreach (var r in rows)
        {
            p.Children.Add(r);
        }
        return p;
    }

    private static Border Chips(bool disabled, params ToggleButton[] chips)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in chips)
        {
            Styled(c, "Style.Chip");
            panel.Children.Add(c);
        }
        var group = Styled(new Border { Child = panel }, "Style.ChipGroup");
        group.IsEnabled = !disabled;
        return group;
    }

    private static Border Card(UIElement content, string style = "Style.Card", double width = double.NaN)
    {
        var grid = new Grid();
        grid.Children.Add(new InnerShadow());
        grid.Children.Add(content);
        return Styled(new Border { Child = grid, Width = width }, style);
    }

    // ---- gallery-controls ----

    private static FrameworkElement BuildControls()
    {
        var left = new StackPanel { Width = 600 };
        var right = new StackPanel { Width = 584, Margin = new Thickness(24, 0, 0, 0) };

        left.Children.Add(Section("ボタン",
            Row(new Button { Content = "保存" }, Disabled(new Button { Content = "保存" }),
                Styled(new Button { Content = "完了" }, "Style.Button.Primary"), Disabled(Styled(new Button { Content = "完了" }, "Style.Button.Primary"))),
            Row(Styled(new Button { Content = "コピー" }, "Style.Button.Small"), Disabled(Styled(new Button { Content = "コピー" }, "Style.Button.Small")),
                Styled(new Button { Content = Icon("Icon.Settings") }, "Style.Button.Icon"), Disabled(Styled(new Button { Content = Icon("Icon.Settings") }, "Style.Button.Icon")),
                Styled(new Button { Content = "ログのフォルダを開く" }, "Style.Button.Link"), Disabled(Styled(new Button { Content = "開く" }, "Style.Button.Link"))),
            Row(Styled(new Button { Content = WindowIcon("Icon.Window.Minimize") }, "Style.Button.Caption"),
                Styled(new Button { Content = WindowIcon("Icon.Window.Maximize") }, "Style.Button.Caption"),
                Styled(new Button { Content = WindowIcon("Icon.Window.Close") }, "Style.Button.CaptionClose"),
                new ToggleButton { Content = "一時停止" }, new ToggleButton { Content = "一時停止中", IsChecked = true }, Disabled(new ToggleButton { Content = "一時停止", IsChecked = true }))));

        left.Children.Add(Section("切り替えのボタンの組",
            Row(Chips(false, new RadioButton { Content = "60秒", IsChecked = true, GroupName = "g1" }, new RadioButton { Content = "5分", GroupName = "g1" }, new RadioButton { Content = "10分", GroupName = "g1" }),
                Chips(true, new RadioButton { Content = "60秒", GroupName = "g2" }, new RadioButton { Content = "5分", IsChecked = true, GroupName = "g2" }, new RadioButton { Content = "10分", GroupName = "g2" })),
            Row(Chips(false, new ToggleButton { Content = "GPU 0", IsChecked = true }, new ToggleButton { Content = "GPU 1" }),
                Chips(false, new ToggleButton { Content = "今" }, new ToggleButton { Content = "推移", IsChecked = true }))));

        left.Children.Add(Section("スイッチ・チェックボックス・ラジオボタン",
            Row(Styled(new CheckBox { Content = "最前面", IsChecked = true }, "Style.Switch"), Styled(new CheckBox { Content = "閉じたらトレイへ" }, "Style.Switch"),
                Disabled(Styled(new CheckBox { Content = "無効", IsChecked = true }, "Style.Switch")), Disabled(Styled(new CheckBox { Content = "無効" }, "Style.Switch"))),
            Row(new CheckBox { Content = "グラフに足す" }, new CheckBox { Content = "選んだ", IsChecked = true }, new CheckBox { Content = "一部", IsChecked = null, IsThreeState = true },
                Disabled(new CheckBox { Content = "無効", IsChecked = true }), Disabled(new CheckBox { Content = "無効" })),
            Row(new RadioButton { Content = "グラフ付き", IsChecked = true, GroupName = "r1" }, new RadioButton { Content = "数字だけ", GroupName = "r1" },
                Disabled(new RadioButton { Content = "無効", IsChecked = true, GroupName = "r2" }), Disabled(new RadioButton { Content = "無効", GroupName = "r3" }))));

        var error = new StackPanel();
        error.Children.Add(new TextBox { Text = "80", Width = 160, HorizontalAlignment = HorizontalAlignment.Left });
        error.Children.Add(Txt("解除値はしきい値より低くしてください", "Style.Text.Error"));
        var combo = new ComboBox { Width = 180 };
        foreach (var s in new[] { "500 ms", "1000 ms", "2000 ms" })
        {
            combo.Items.Add(s);
        }
        combo.SelectedIndex = 1;
        var comboOff = new ComboBox { Width = 140, ItemsSource = new[] { "1 分" }, SelectedIndex = 0, IsEnabled = false };
        var editable = new ComboBox { Width = 160, IsEditable = true, Text = "CPU Package" };
        left.Children.Add(Section("入力欄・選択・日付",
            Row(new TextBox { Text = "CPU パッケージ", Width = 200 }, new TextBox { Width = 120 }, Disabled(new TextBox { Text = "無効", Width = 120 })),
            Row(error),
            Row(combo, comboOff, editable),
            Row(new DatePicker { SelectedDate = new DateTime(2026, 11, 28), Width = 180 }, new DatePicker { Width = 180 }, Disabled(new DatePicker { SelectedDate = new DateTime(2026, 11, 1), Width = 180 }))));

        var barHot = Styled(new ProgressBar { Value = 65, Width = 240, Height = 10 }, "Style.Bar");
        barHot.SetResourceReference(Control.ForegroundProperty, "Brush.Temp");
        left.Children.Add(Section("スライダー・棒",
            Row(new Slider { Width = 240, Minimum = 50, Maximum = 100, Value = 75 }, Disabled(new Slider { Width = 200, Value = 3 })),
            Row(Styled(new ProgressBar { Value = 42, Width = 240 }, "Style.Bar"), barHot),
            Row(new ProgressBar { Value = 20, Width = 240 }, Disabled(Styled(new ProgressBar { Value = 70, Width = 240 }, "Style.Bar")))));

        var texts = new StackPanel();
        foreach (var (key, sample) in new[]
        {
            ("Style.Text.Title", "ダッシュボード(Title 22)"), ("Style.Text.Heading", "CPU(Heading 16)"), ("Style.Text.Body", "本文の文字(Body 14)"),
            ("Style.Text.Table", "CPU Package 65.2 °C(Table 13)"), ("Style.Text.Caption", "ラベル・凡例(Caption 12)"),
            ("Style.Text.Small", "CPU と GPU の電力だけの目安。PC 全体の消費電力ではない。(Small 11)"), ("Style.Text.Number", "0123456789 1.212 V(Number)"),
            ("Style.Text.Error", "1つのグラフに出せるのは 8 本までです(Error)"),
        })
        {
            texts.Children.Add(Gap(Txt(sample, key), 0, 4));
        }
        left.Children.Add(Section("文字", texts));

        // 右の列
        var cardBody = new StackPanel();
        cardBody.Children.Add(Txt("CPU", "Style.Text.Heading"));
        cardBody.Children.Add(Gap(Txt("Intel Core i7-12700K", "Style.Text.Caption"), 0, 8));
        cardBody.Children.Add(Txt("カード(Style.Card)", "Style.Text.Table"));
        var buttonBody = new StackPanel();
        buttonBody.Children.Add(Txt("メモリ", "Style.Text.Heading"));
        buttonBody.Children.Add(Txt("押せるカード", "Style.Text.Caption"));
        var buttonOff = new StackPanel();
        buttonOff.Children.Add(Txt("ストレージ", "Style.Text.Heading"));
        buttonOff.Children.Add(Txt("無効", "Style.Text.Caption"));
        var panelBody = new StackPanel();
        panelBody.Children.Add(Gap(Txt("カードの設定", "Style.Text.Heading"), 0, 8));
        panelBody.Children.Add(Txt("右のパネル(Style.Panel)", "Style.Text.Caption"));
        right.Children.Add(Section("カード・パネル",
            Row(Card(cardBody, width: 280), Styled(new Button { Content = buttonBody, Width = 136 }, "Style.Card.Button"),
                Disabled(Styled(new Button { Content = buttonOff, Width = 136 }, "Style.Card.Button"))),
            Row(Card(panelBody, "Style.Panel", 340))));

        var note = new StackPanel { Orientation = Orientation.Horizontal };
        note.Children.Add(new TextBlock { Text = "記録中「夜のレイド」 0:42:10", VerticalAlignment = VerticalAlignment.Center });
        var info = new DockPanel { LastChildFill = true };
        var copy = Styled(new Button { Content = "コピー", Margin = new Thickness(12, 0, 0, 0) }, "Style.Button.Small");
        DockPanel.SetDock(copy, Dock.Right);
        info.Children.Add(copy);
        info.Children.Add(new TextBlock { Text = "PawnIO が入っていないため、一部のセンサーが読めません", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        var sep = Styled(new Border { Width = 560, Margin = new Thickness(0, 4, 0, 12) }, "Style.Separator");
        right.Children.Add(Section("印・帯・区切り線",
            Row(Styled(new Border { Child = new TextBlock { Text = "制限中(熱)" } }, "Style.Badge"), Styled(new Border { Child = new TextBlock { Text = "当たった" } }, "Style.Badge")),
            Gap(Styled(new Border { Child = info, Width = 560 }, "Style.Banner.Info"), 0, 8),
            Gap(Styled(new Border { Child = note, Width = 560 }, "Style.Banner.Note"), 0, 8),
            sep));

        var list = Styled(new ListBox { Width = 270, Height = 140 }, "Style.List");
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "Style.ListRow");
        foreach (var s in new[] { "CPU Package  65.2 °C", "CPU Core #1  61.0 °C", "CPU Core #2  63.5 °C", "Core Max  66.0 °C", "Core Average  62.1 °C" })
        {
            list.Items.Add(s);
        }
        list.SelectedIndex = 1;
        var nav = Styled(new ListBox { Width = 220, Height = 140 }, "Style.Nav");
        nav.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "Style.NavItem");
        foreach (var s in new[] { "ダッシュボード", "CPU", "GPU" })
        {
            nav.Items.Add(s);
        }
        nav.SelectedIndex = 0;
        var navHost = new Border { Child = nav };
        navHost.SetResourceReference(Border.BackgroundProperty, "Brush.Side");
        right.Children.Add(Section("一覧の行・ナビゲーション", Row(list, navHost)));

        // ポップアップの中身を直に置く。ContextMenu と ToolTip は親を持てないので、同じ見た目の枠に項目だけを入れる
        var menuItems = new StackPanel { Width = 220 };
        Grid.SetIsSharedSizeScope(menuItems, true);
        menuItems.Children.Add(new MenuItem { Header = "センサーを選ぶ" });
        menuItems.Children.Add(new MenuItem { Header = "最前面", IsCheckable = true, IsChecked = true, InputGestureText = "Ctrl+Alt+T" });
        var opacity = new MenuItem { Header = "不透明度" };
        opacity.Items.Add(new MenuItem { Header = "50%" });
        menuItems.Children.Add(opacity);
        menuItems.Children.Add(new Separator { Style = (Style)Application.Current.FindResource(MenuItem.SeparatorStyleKey) });
        menuItems.Children.Add(new MenuItem { Header = "別名を付ける", IsEnabled = false });
        menuItems.Children.Add(new MenuItem { Header = "閉じる" });
        var menu = PopupLike(menuItems, 4, "Type.Table");
        CheckPopupTemplates();
        var tip = PopupLike(new TextBlock { Text = "最小・最大・平均をリセット" }, 0, "Type.Caption");
        tip.Padding = new Thickness(8, 4, 8, 4);
        var items = new StackPanel { Width = 180 };
        foreach (var (s, sel) in new[] { ("500 ms", false), ("1000 ms", true), ("2000 ms", false) })
        {
            items.Children.Add(new ComboBoxItem { Content = s, IsSelected = sel });
        }
        var itemsHost = Styled(new Border { Child = items, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Top }, "Style.Panel");
        var calendar = new Calendar { DisplayDate = new DateTime(2026, 11, 1), SelectedDate = new DateTime(2026, 11, 20), VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(Section("開いた時の中身(メニュー・ツールチップ・選択の項目・カレンダー)",
            Row(menu, tip, itemsHost),
            Row(calendar, ScrollBars())));

        var root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(left);
        root.Children.Add(right);
        return root;
    }

    /// <summary>親を持てない ContextMenu と ToolTip のテンプレートを、置かずに当てて大きさを測る(テンプレートが壊れていれば例外で止まる)。</summary>
    private static void CheckPopupTemplates()
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "閉じる" });
        var tip = new ToolTip { Content = "最小・最大・平均をリセット" };
        foreach (var c in new Control[] { menu, tip })
        {
            if (!c.ApplyTemplate() || VisualTreeHelper.GetChildrenCount(c) == 0)
            {
                throw new InvalidOperationException(c.GetType().Name + " のテンプレートが当たりません");
            }
            c.Measure(new Size(400, 400));
            Console.WriteLine($"{c.GetType().Name} のテンプレート: {c.DesiredSize.Width:0} x {c.DesiredSize.Height:0}");
        }
    }

    /// <summary>右クリックのメニューとツールチップの枠と同じ見た目(Lists.xaml・Base.xaml のテンプレートの写し)。</summary>
    private static Border PopupLike(UIElement child, double padding, string fontSizeKey)
    {
        var b = new Border { Child = child, Padding = new Thickness(padding), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0) };
        b.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        b.SetResourceReference(Border.BorderBrushProperty, "Brush.Stroke");
        b.SetResourceReference(Border.BorderThicknessProperty, "Border.Line");
        b.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        b.SetResourceReference(TextElement.ForegroundProperty, "Brush.Text");
        b.SetResourceReference(TextElement.FontFamilyProperty, "Font.Body");
        b.SetResourceReference(TextElement.FontSizeProperty, fontSizeKey);
        return b;
    }

    private static FrameworkElement ScrollBars()
    {
        var grid = new Grid { Width = 180, Height = 160 };
        var v = new ScrollBar { Orientation = Orientation.Vertical, Maximum = 100, ViewportSize = 30, Value = 20, HorizontalAlignment = HorizontalAlignment.Left };
        var h = new ScrollBar { Orientation = Orientation.Horizontal, Maximum = 100, ViewportSize = 50, Value = 50, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 0, 0) };
        grid.Children.Add(v);
        grid.Children.Add(h);
        grid.Children.Add(Txt("スクロールバー", "Style.Text.Caption").WithMargin(new Thickness(24, 0, 0, 0)));
        return grid;
    }

    private static T WithMargin<T>(this T e, Thickness t) where T : FrameworkElement
    {
        e.Margin = t;
        e.VerticalAlignment = VerticalAlignment.Top;
        return e;
    }

    // ---- gallery-values ----

    private static ValueDisplay? _rising;

    /// <summary>直近の値を積み、最後の値は動かさずに描く(値なしを挟むと動きが切れる)。</summary>
    private static void FeedRising()
    {
        if (_rising is not { } d)
        {
            return;
        }
        foreach (var v in new[] { 58.0, 59.1, 60.4, 61.0, 62.2, 62.9, 63.5, 64.1, 64.6, 65.0 })
        {
            d.Value = v;
        }
        d.Value = null;
        d.Value = 65.2;
    }

    private static FrameworkElement BuildValues()
    {
        var display = Application.Current.Resources["Skin.Display"] is ValueDisplayKind k ? k : ValueDisplayKind.BigNumber;
        var tape = display == ValueDisplayKind.Tape;
        // 仕様書 9.15: 丸型計器とテープで目盛りの間隔が違う(ページが Skin.Display で選んで渡す想定)
        var temp = new GaugeSpec(20, 110, tape ? 5 : 10, tape ? 1 : 5, 6, [new GaugeBand(85, 90, false), new GaugeBand(90, 110, true)]);
        var load = new GaugeSpec(0, 100, 10, tape ? 2 : 5, 2.5, []);

        ValueDisplay Temp(bool large, double? value, string text) => new()
        {
            Label = "CPU 温度", ValueText = text, Unit = "°C", Value = value, BrushKey = "Brush.Temp", Large = large, Gauge = temp,
            DialCaption = tape ? "CPU TEMP °C" : "温度 °C",
        };
        ValueDisplay Load(bool large) => new()
        {
            Label = "CPU 使用率", ValueText = "42", Unit = "%", Value = 42, BrushKey = "Brush.Load", Large = large, Gauge = load,
            DialCaption = tape ? "CPU LOAD %" : "使用率 %",
        };
        ValueDisplay Volt(bool large) => new()
        {
            Label = "CPU 電圧", ValueText = "1.212", Unit = "V", Value = 1.212, BrushKey = "Brush.Text", Large = large,
        };

        // テープの変化の向きを見せるため、子の部品ができた後(AfterLayout)に直近の値を積む
        var rising = Temp(true, 65.2, "65.2");
        _rising = rising;

        var grid = new UniformGrid { Columns = 4 };
        void Add(string caption, ValueDisplay d)
        {
            var body = new StackPanel();
            var head = Txt(caption, "Style.Text.Caption");
            head.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(Gap(head, 0, 12));
            d.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(d);
            grid.Children.Add(Gap(Card(body), 16, 16));
        }
        Add("温度 65.2(範囲 20〜110・帯 85〜90 / 90〜)Large", rising);
        Add("使用率 42(0〜100)Large", Load(true));
        Add("電圧 1.212(範囲なし)Large", Volt(true));
        Add("温度 118.4(範囲の外)", Temp(false, 118.4, "118.4"));
        Add("温度 65.2", Temp(false, 65.2, "65.2"));
        Add("使用率 42", Load(false));
        Add("電圧 1.212(範囲なし)", Volt(false));
        Add("温度 値なし", Temp(false, null, "—"));

        // スパークラインと縁取りの文字
        var wave = Enumerable.Range(0, 40).Select(i => i is 22 or 23 ? double.NaN : 60 + 6 * Math.Sin(i / 4.0) + i * 0.1).ToList();
        var usage = Enumerable.Range(0, 30).Select(i => 30 + 25 * Math.Abs(Math.Sin(i / 3.0))).ToList();
        var s1 = new Sparkline { Margin = new Thickness(0, 0, 16, 0) };
        s1.SetData(wave, "Brush.Temp");
        var s2 = new Sparkline { Margin = new Thickness(0, 0, 16, 0) };
        s2.SetData(usage, "Brush.Load");
        var s3 = new Sparkline { Width = 60, Height = 16, Margin = new Thickness(0, 0, 24, 0) };
        s3.SetData(wave, "Brush.Temp");

        var wall = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (thickness, outlineKey) in new[] { (0.0, "Brush.Shade"), (1.0, "Brush.Shade"), (2.0, "Brush.Shade"), (2.0, "Brush.Shine") })
        {
            var t = new OutlinedText { Text = "CPU 65 °C", FontSize = 20, OutlineThickness = thickness, Margin = new Thickness(12, 6, 12, 6) };
            t.SetResourceReference(OutlinedText.FontFamilyProperty, "Font.Number");
            t.SetResourceReference(OutlinedText.OutlineProperty, outlineKey);
            if (outlineKey == "Brush.Shine")
            {
                t.SetResourceReference(OutlinedText.FillProperty, "Brush.Tray.Ink");
            }
            else
            {
                t.SetResourceReference(OutlinedText.FillProperty, "Brush.Shine");
            }
            wall.Children.Add(t);
        }
        var wallHost = new Border { Child = wall, VerticalAlignment = VerticalAlignment.Center };
        wallHost.SetResourceReference(Border.BackgroundProperty, "Brush.Preview.Wall");

        var extras = new StackPanel { Orientation = Orientation.Horizontal };
        extras.Children.Add(Txt("スパークライン", "Style.Text.Caption").WithMargin(new Thickness(0, 4, 12, 0)));
        extras.Children.Add(s1);
        extras.Children.Add(s2);
        extras.Children.Add(s3);
        extras.Children.Add(Txt("縁取りの文字(なし / 1 px / 2 px / 白)", "Style.Text.Caption").WithMargin(new Thickness(0, 4, 12, 0)));
        extras.Children.Add(wallHost);

        var root = new StackPanel { Margin = new Thickness(24, 20, 8, 20) };
        root.Children.Add(grid);
        root.Children.Add(Gap(Card(extras), 16, 0));
        var layers = new Grid();
        layers.Children.Add(root);
        layers.Children.Add(new Scanlines());
        return layers;
    }
}
