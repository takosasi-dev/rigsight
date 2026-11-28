// まだ中身の無いページの仮の姿(題だけ出す)。各ページができたら使われなくなる。
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Shell;
using RigSight.Core.Model;

namespace RigSight.App.Pages;

public abstract class PlaceholderPage : Border, IPage
{
    protected PlaceholderPage(string title)
    {
        var text = new TextBlock { Text = title };
        text.SetResourceReference(StyleProperty, "Style.Text.Title");
        Child = text;
    }

    public void OnShown(object? arg)
    {
    }

    public void OnHidden()
    {
    }

    public void OnSample(SampleBatch batch)
    {
    }

    public void OnCatalogChanged()
    {
    }
}
