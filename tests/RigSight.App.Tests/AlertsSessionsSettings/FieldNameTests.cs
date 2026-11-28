// 設定の欄(Ui.Field): 見出しを中の最初の入力の部品の名前にする(読み上げで何の欄か分かるように)。名前がある物とボタン類には付けない。
using System.Windows.Automation;
using System.Windows.Controls;
using SettingsUi = RigSight.App.Pages.Settings.Ui;

namespace RigSight.App.Tests.AlertsSessionsSettings;

public sealed class FieldNameTests
{
    [Fact]
    public void Field_入力欄と単位の並び_入力欄に見出しの名前を付ける() => Sta.Run(() =>
    {
        var box = new TextBox();
        var row = new StackPanel { Children = { box, new TextBlock { Text = "円/kWh" } } };

        SettingsUi.Field("単価(0.01〜1000)", row);

        Assert.Equal("単価(0.01〜1000)", AutomationProperties.GetName(box));
    });

    [Fact]
    public void Field_名前が付いている入力欄_上書きしない() => Sta.Run(() =>
    {
        var box = new TextBox();
        AutomationProperties.SetName(box, "オーバーレイの表示切替");

        SettingsUi.Field("見出し", box);

        Assert.Equal("オーバーレイの表示切替", AutomationProperties.GetName(box));
    });

    [Fact]
    public void Field_切り替えのボタン_自分の文字で読まれるので付けない() => Sta.Run(() =>
    {
        var chip = new RadioButton { Content = "5 秒" };

        SettingsUi.Field("ログの間隔", new Border { Child = chip });

        Assert.Equal("", AutomationProperties.GetName(chip));
    });
}
