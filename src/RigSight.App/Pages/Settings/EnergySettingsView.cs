// 設定の「電力量」: 単価(円/kWh、0.01〜1000。空なら金額を出さない。FR-69)と、D-24 の注意書き(INV-13。必ず出す)。
using System.Windows;
using System.Windows.Controls;

namespace RigSight.App.Pages.Settings;

internal sealed class EnergySettingsView : StackPanel
{
    public const string Disclaimer = "CPU と GPU の電力だけの目安。PC 全体の消費電力ではない。";

    public EnergySettingsView(SettingsContext c)
    {
        var box = Ui.OptionalNumberBox("Settings.Price", c.Settings.Energy.PricePerKwh, 0.01, 1000, price =>
        {
            c.Settings.Energy.PricePerKwh = price;
            return c.Commit();
        });
        var unit = Ui.Text("円/kWh");
        unit.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Sub");
        Children.Add(Ui.Field("単価(0.01〜1000)", Ui.Row(box, unit), hint: "空にすると金額を出しません"));

        var note = new TextBlock { Text = Disclaimer, TextWrapping = TextWrapping.Wrap };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Note.Text");
        var band = new Border { Child = note, HorizontalAlignment = HorizontalAlignment.Left };
        band.SetResourceReference(StyleProperty, "Style.Banner.Note");
        Children.Add(Ui.Id(band, "Settings.EnergyNote"));
    }
}
