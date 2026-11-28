// 小窓(仕様書 FR-40・FR-43、画面設計書 8.1)。選んだ 1〜8 個のセンサーの表示名・現在値・直近 60 秒の小さい折れ線を1行ずつ出す。
// 出したときにフォーカスを奪わない。ドラッグで動かし、位置を設定に覚える。外の影は重ねた矩形で描く。
// 右クリックで「センサーを選ぶ」「最前面」「不透明度」「閉じる」。
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using RigSight.App.Controls;
using RigSight.App.Services;
using RigSight.Core.Format;
using RigSight.Core.Layout;
using RigSight.Core.Model;

namespace RigSight.App.Windows;

public sealed class MiniWindow : Window
{
    public const double CardWidth = 280, RowHeight = 36, TitleHeight = 32, BodyPadding = 16, ShadowOffset = 8;
    public static readonly int[] OpacitySteps = [50, 75, 90, 100];

    private readonly AppServices _services;
    private readonly MiniController _controller;
    private readonly StackPanel _rows = new();
    private readonly Border _card;
    private readonly Path _pinIcon;
    private readonly List<(string Ref, TextBlock Value, Sparkline Spark)> _cells = [];
    private bool _closingForReal;

    public MiniWindow(AppServices services, MiniController controller)
    {
        _services = services;
        _controller = controller;
        Title = "RigSight 小窓";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SetResourceReference(BackgroundProperty, "Brush.Transparent");
        SetResourceReference(FontFamilyProperty, "Font.Body");
        SetResourceReference(ForegroundProperty, "Brush.Text");
        AutomationProperties.SetAutomationId(this, "Mini.Window");

        // 題の帯
        var title = new TextBlock { Text = "RigSight 小窓", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        title.SetResourceReference(StyleProperty, "Style.Text.Caption");
        var pin = IconButton("Icon.Pin", "最前面の切り替え", "Mini.Topmost", out _pinIcon);
        pin.Click += (_, _) => SetTopmost(!_services.Settings.Mini.Topmost);
        var close = IconButton("Icon.Close", "閉じる", "Mini.Close", out _);
        close.Click += (_, _) => _controller.Toggle();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 4, 2) };
        buttons.Children.Add(pin);
        buttons.Children.Add(close);
        var titleBar = new Grid { Height = TitleHeight, Children = { title, buttons } };
        titleBar.SetResourceReference(Panel.BackgroundProperty, "Brush.Transparent");

        _rows.Margin = new Thickness(12, 4, 12, 12);
        var body = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(titleBar, Dock.Top);
        body.Children.Add(titleBar);
        body.Children.Add(_rows);

        var card = new Border { Width = CardWidth, Child = body, Margin = new Thickness(0, 0, 0, ShadowOffset) };
        _card = card;
        card.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.Stroke");
        card.SetResourceReference(Border.BorderThicknessProperty, "Border.Card");
        card.SetResourceReference(Border.CornerRadiusProperty, "Radius.Card");

        // 外の影: 8 px 下に黒 0.35。下へ 2 px ずつずらした矩形を 4 枚重ね、いちばん濃い所が 0.35 になるようにする(縁がぼける)
        var root = new Grid();
        for (var i = 1; i <= 4; i++)
        {
            var shadow = new Border { Opacity = 0.1, Margin = new Thickness(0, ShadowOffset * i / 4, 0, ShadowOffset - ShadowOffset * i / 4), IsHitTestVisible = false };
            shadow.SetResourceReference(Border.BackgroundProperty, "Brush.Shade");
            shadow.SetResourceReference(Border.CornerRadiusProperty, "Radius.Card");
            root.Children.Add(shadow);
        }
        root.Children.Add(card);
        Content = root;

        card.MouseLeftButtonDown += OnDragStart;
        card.ContextMenu = BuildMenu();
        Closing += (_, e) =>
        {
            if (!_closingForReal)
            {
                // Alt+F4 などで閉じられたら、隠すだけにする(窓口の状態とそろえる)
                e.Cancel = true;
                if (_controller.IsVisible)
                {
                    _controller.Toggle();
                }
            }
        };
        ApplySettings();
    }

    /// <summary>最前面・不透明度・行を設定から当て直す。</summary>
    public void ApplySettings()
    {
        var mini = _services.Settings.Mini;
        Topmost = mini.Topmost;
        Opacity = Math.Clamp(mini.Opacity, 0.5, 1.0);
        _pinIcon.SetResourceReference(Shape.StrokeProperty, mini.Topmost ? "Brush.Accent" : "Brush.Sub");
        BuildRows();
    }

    /// <summary>値と折れ線を更新する。</summary>
    public void OnSample(SampleBatch? batch)
    {
        var catalog = _services.Catalog;
        foreach (var (valueRef, value, spark) in _cells)
        {
            var kind = RefText.KindOf(catalog, valueRef);
            value.Text = ValueFormat.FormatWithUnit(kind, batch is null ? null : _services.Value(valueRef, batch));
            var points = catalog.Resolve(valueRef) is { } key ? _services.Ring.Snapshot(key, 60) : [];
            spark.SetData([.. points.Select(p => p.Value ?? double.NaN)], "Brush.Load");
        }
    }

    /// <summary>覚えた位置に出す。見えない位置・覚えていないなら主モニタの作業領域の右上(FR-43)。</summary>
    public void PlaceAndShow()
    {
        var mini = _services.Settings.Mini;
        var height = Math.Max(1, _cells.Count) * RowHeight + TitleHeight + BodyPadding + ShadowOffset;
        var rect = Placement.Mini(mini.Left, mini.Top, _card.Width, height, Monitors.WorkAreasDip());
        Left = rect.X;
        Top = rect.Y;
        Show();
    }

    public void SavePosition()
    {
        if (!IsVisible || double.IsNaN(Left) || double.IsNaN(Top))
        {
            return;
        }
        var mini = _services.Settings.Mini;
        if (mini.Left == Left && mini.Top == Top)
        {
            return;
        }
        mini.Left = Left;
        mini.Top = Top;
        _services.Commit();
    }

    public void CloseForReal()
    {
        _closingForReal = true;
        Close();
    }

    private void BuildRows()
    {
        _rows.Children.Clear();
        _cells.Clear();
        var catalog = _services.Catalog;
        var scale = TryFindResource("Type.Scale") is double s ? s : 1.0;
        // 文字を大きくしたときは、名前が「CPU…」と切れないよう、幅も同じ倍率で広げる
        _card.Width = CardWidth * scale;
        foreach (var valueRef in _services.Settings.Mini.Sensors)
        {
            var name = new TextBlock { Text = RefText.DisplayName(catalog, valueRef), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(StyleProperty, "Style.Text.Caption");
            var value = new TextBlock
            {
                Text = ValueFormat.NoValue,
                FontSize = 17 * scale,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(8, 0, 8, 0),
            };
            value.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Number");
            value.SetResourceReference(TextBlock.FontWeightProperty, "Font.NumberWeight");
            value.SetResourceReference(TextBlock.FontStretchProperty, "Font.NumberStretch");
            value.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
            System.Windows.Documents.Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            var spark = new Sparkline { Width = 100, Height = 24, VerticalAlignment = VerticalAlignment.Center };
            var row = new Grid { Height = RowHeight };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(value, 1);
            Grid.SetColumn(spark, 2);
            row.Children.Add(name);
            row.Children.Add(value);
            row.Children.Add(spark);
            AutomationProperties.SetName(row, name.Text);
            _rows.Children.Add(row);
            _cells.Add((valueRef, value, spark));
        }
        if (_cells.Count == 0)
        {
            var hint = new TextBlock { Text = "右クリックでセンサーを選ぶ", Height = RowHeight, Padding = new Thickness(0, 8, 0, 0) };
            hint.SetResourceReference(StyleProperty, "Style.Text.Caption");
            _rows.Children.Add(hint);
        }
    }

    private void OnDragStart(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }
        DragMove();
        SavePosition();
    }

    private void SetTopmost(bool on)
    {
        _services.Settings.Mini.Topmost = on;
        _services.Commit();
        ApplySettings();
    }

    private void SetOpacity(int percent)
    {
        _services.Settings.Mini.Opacity = percent / 100.0;
        _services.Commit();
        ApplySettings();
    }

    /// <summary>メニューは1つだけ作り、開くたびにチェックを今の設定に合わせる。</summary>
    private ContextMenu BuildMenu()
    {
        var mini = _services.Settings.Mini;
        var menu = new ContextMenu();
        var steps = new List<(int Step, MenuItem Item)>();
        var choose = new MenuItem { Header = "センサーを選ぶ" };
        choose.Click += (_, _) => _controller.RequestSettings();
        var topmost = new MenuItem { Header = "最前面", IsCheckable = true, IsChecked = mini.Topmost };
        topmost.Click += (_, _) => SetTopmost(topmost.IsChecked);
        var opacity = new MenuItem { Header = "不透明度" };
        foreach (var step in OpacitySteps)
        {
            var item = new MenuItem { Header = $"{step}%", IsCheckable = true, IsChecked = (int)Math.Round(mini.Opacity * 100) == step };
            item.Click += (_, _) => SetOpacity(step);
            opacity.Items.Add(item);
            steps.Add((step, item));
        }
        menu.Opened += (_, _) =>
        {
            var now = _services.Settings.Mini;
            topmost.IsChecked = now.Topmost;
            foreach (var (step, item) in steps)
            {
                item.IsChecked = (int)Math.Round(now.Opacity * 100) == step;
            }
        };
        var close = new MenuItem { Header = "閉じる" };
        close.Click += (_, _) => _controller.Toggle();
        menu.Items.Add(choose);
        menu.Items.Add(topmost);
        menu.Items.Add(opacity);
        menu.Items.Add(new Separator());
        menu.Items.Add(close);
        return menu;
    }

    private static Button IconButton(string iconKey, string name, string automationId, out Path icon)
    {
        icon = new Path { Width = 16, Height = 16, Stretch = Stretch.Uniform, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
        icon.SetResourceReference(Path.DataProperty, iconKey);
        icon.SetBinding(Shape.StrokeProperty, new Binding(nameof(Foreground)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var button = new Button { Content = icon, Width = 28, Height = 28 };
        button.SetResourceReference(StyleProperty, "Style.Button.Icon");
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetAutomationId(button, automationId);
        button.ToolTip = name;
        return button;
    }
}
