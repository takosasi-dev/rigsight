// 設定の「取得とログ」の中の FPS の欄: 「FPS を測る」(既定オフ)、今の状態(測れない理由・対象のプロセス)、対象にしないプロセスの名前の一覧。
// FPS の取得元が無い時(撮影・試験)は作らない(呼び側が AppServices.Fps を見る)。状態は取得のたびに書き直す。
using System.Windows;
using System.Windows.Controls;
using RigSight.Core.Fps;
using RigSight.Core.Model;
using RigSight.Core.Settings;

namespace RigSight.App.Pages.Settings;

internal sealed class FpsSettingsView : StackPanel
{
    public const string SwitchText = "FPS を測る";
    public const string Hint = "ゲームのプロセスには触らず、Windows の記録(ETW)から画面を出した回数を数えます。管理者で起動している時だけ測れます。";
    public const string ExcludedLabel = "対象にしないプロセス(exe の名前を 1 行に 1 つ。32 個まで)";
    public const string NoTarget = "測っています(画面を出しているプロセスがありません)";

    private readonly SettingsContext _c;
    private readonly FpsMeter _meter;
    private readonly TextBlock _status;

    public FpsSettingsView(SettingsContext c, FpsMeter meter)
    {
        _c = c;
        _meter = meter;
        var s = c.Settings.Fps;
        Children.Add(Ui.Switch(SwitchText, s.Enabled, on =>
        {
            _c.Settings.Fps.Enabled = on;
            _c.Commit();
            Refresh();
        }, "Settings.FpsEnabled"));
        var hint = Ui.Caption(Hint);
        hint.Margin = new Thickness(0, 4, 0, 0);
        Children.Add(hint);
        _status = Ui.Id(Ui.Text(""), "Settings.FpsStatus");
        _status.Margin = new Thickness(0, 8, 0, 0);
        Children.Add(_status);

        var box = Ui.Id(new TextBox
        {
            Text = string.Join(Environment.NewLine, s.ExcludedProcesses),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 96,
            MaxWidth = 420,
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 280,
            VerticalContentAlignment = VerticalAlignment.Top,
        }, "Settings.FpsExcluded");
        System.Windows.Automation.AutomationProperties.SetName(box, ExcludedLabel);
        var error = Ui.Error();
        box.LostFocus += (_, _) =>
        {
            var (names, dropped) = ExcludedNames.Parse(box.Text);
            Ui.Show(error, dropped > 0 ? $"使えない名前・重複・32 個を超えた分を {dropped} 個外しました" : null);
            box.Text = string.Join(Environment.NewLine, names);
            if (!names.SequenceEqual(_c.Settings.Fps.ExcludedProcesses, StringComparer.Ordinal))
            {
                _c.Settings.Fps.ExcludedProcesses = names;
                _c.Commit();
            }
        };
        var field = Ui.Field(ExcludedLabel, box, hint: "自分(RigSight)と dwm.exe は、書かなくても対象にしません", error: error);
        field.Margin = new Thickness(0, 20, 0, 20);
        Children.Add(field);

        Refresh();
        Loaded += (_, _) => c.Services.UiSample += OnSample;
        Unloaded += (_, _) => c.Services.UiSample -= OnSample;
    }

    /// <summary>今の状態の1行。オフの間は出さない。</summary>
    public static string? StatusText(bool enabled, PresentFeedState state, string? error, string? target) =>
        !enabled ? null
        : state == PresentFeedState.Unavailable ? "測れません: " + (error ?? "理由が分かりません")
        : state == PresentFeedState.Running ? (target is null ? NoTarget : "測っています: " + target)
        : null;

    private void OnSample(SampleBatch _) => Refresh();

    private void Refresh()
    {
        var text = StatusText(_c.Settings.Fps.Enabled, _meter.State, _meter.ErrorFirstLine, _meter.TargetName);
        _status.Text = text ?? "";
        _status.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        _status.SetResourceReference(TextBlock.ForegroundProperty, _meter.State == PresentFeedState.Unavailable ? "Brush.Danger" : "Brush.Sub");
    }
}
