// 設定の「セッションと診断」: 自動セッション(FR-90。始め 50〜100%・終わり 0〜50%・秒数 30〜600)と、
// 放置中の高負荷の通知(FR-91。操作の無い時間 5〜120 分・使用率 20〜100%・続く時間)。範囲は見出しに出し、外の値は端に寄せる。
using System.Windows;
using System.Windows.Controls;

namespace RigSight.App.Pages.Settings;

internal sealed class SessionSettingsView : ScrollViewer
{
    /// <summary>放置の「続く時間」は仕様に範囲が無いので、操作の無い時間と同じ上限にした(報告済み)。</summary>
    private const int MaxSustainMinutes = 120;

    public SessionSettingsView(SettingsContext c)
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
        var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var a = c.Settings.AutoSession;
        var i = c.Settings.IdleAlert;

        var autoFields = new StackPanel { Margin = new Thickness(0, 16, 0, 8), IsEnabled = a.Enabled };
        autoFields.Children.Add(Ui.Field("始めのしきい値(GPU の使用率。50〜100)", Unit(Ui.IntBox("Settings.AutoStartLoad", a.StartLoadPct, 50, 100, v =>
        {
            c.Settings.AutoSession.StartLoadPct = v;
            return c.Commit();
        }), "%")));
        autoFields.Children.Add(Ui.Field("始めるまでの秒数(30〜600)", Unit(Ui.IntBox("Settings.AutoStartSeconds", a.StartSeconds, 30, 600, v =>
        {
            c.Settings.AutoSession.StartSeconds = v;
            return c.Commit();
        }), "秒")));
        autoFields.Children.Add(Ui.Field("終わりのしきい値(GPU の使用率。0〜50)", Unit(Ui.IntBox("Settings.AutoEndLoad", a.EndLoadPct, 0, 50, v =>
        {
            c.Settings.AutoSession.EndLoadPct = v;
            return c.Commit();
        }), "%")));
        autoFields.Children.Add(Ui.Field("終えるまでの秒数(30〜600)", Unit(Ui.IntBox("Settings.AutoEndSeconds", a.EndSeconds, 30, 600, v =>
        {
            c.Settings.AutoSession.EndSeconds = v;
            return c.Commit();
        }), "秒")));
        panel.Children.Add(Ui.Switch("自動でセッションを始める", a.Enabled, on =>
        {
            c.Settings.AutoSession.Enabled = on;
            if (c.Commit())
            {
                autoFields.IsEnabled = on;
            }
        }, "Settings.AutoSession"));
        panel.Children.Add(autoFields);

        var idleFields = new StackPanel { Margin = new Thickness(0, 16, 0, 0), IsEnabled = i.Enabled };
        idleFields.Children.Add(Ui.Field("操作の無い時間(5〜120)", Unit(Ui.IntBox("Settings.IdleMinutes", i.IdleMinutes, 5, 120, v =>
        {
            c.Settings.IdleAlert.IdleMinutes = v;
            return c.Commit();
        }), "分")));
        idleFields.Children.Add(Ui.Field("使用率のしきい値(CPU 全体か GPU。20〜100)", Unit(Ui.IntBox("Settings.IdleLoad", i.LoadPct, 20, 100, v =>
        {
            c.Settings.IdleAlert.LoadPct = v;
            return c.Commit();
        }), "%")));
        idleFields.Children.Add(Ui.Field($"続く時間(1〜{MaxSustainMinutes})", Unit(Ui.IntBox("Settings.IdleSustain", i.SustainMinutes, 1, MaxSustainMinutes, v =>
        {
            c.Settings.IdleAlert.SustainMinutes = v;
            return c.Commit();
        }), "分")));
        panel.Children.Add(Ui.Switch("放置中の高負荷を知らせる", i.Enabled, on =>
        {
            c.Settings.IdleAlert.Enabled = on;
            if (c.Commit())
            {
                idleFields.IsEnabled = on;
            }
        }, "Settings.IdleAlert"));
        panel.Children.Add(idleFields);
        Content = panel;
    }

    private static StackPanel Unit(TextBox box, string unit)
    {
        var u = Ui.Text(unit);
        u.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Sub");
        return Ui.Row(box, u);
    }
}
