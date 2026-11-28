// ダッシュボードのストレージの表: 名前が名前の列に入りきらない時だけ、名前を 1 行使って値を下の行に回す(文字 150% で「Exam…」と切れた)。
using System.Windows;
using System.Windows.Controls;
using RigSight.App.Pages.Dashboard;

namespace RigSight.App.Tests.Dashboard;

public sealed class DriveNamesTests
{
    /// <summary>名前の * の列と、値の 3 列(幅 60 ずつ)。1 台ぶん(2 行)を置いて、幅を決めて並べる。</summary>
    private static (Grid Grid, TextBlock Name, TextBlock[] Cells) Table(string name, double width)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < 3; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var text = new TextBlock { Text = name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
        grid.Children.Add(text);
        var cells = Enumerable.Range(1, 3).Select(c =>
        {
            var t = new TextBlock { Text = "47.0 °C" };
            Grid.SetColumn(t, c);
            grid.Children.Add(t);
            return t;
        }).ToArray();
        grid.Measure(new Size(width, double.PositiveInfinity));
        grid.Arrange(new Rect(0, 0, width, grid.DesiredSize.Height));
        return (grid, text, cells);
    }

    [Theory]
    [InlineData(400, false)] // 名前の列 220: 入る
    [InlineData(250, true)]  // 名前の列 70: 「Example SSD 1TB」は入らない
    public void PlaceDriveNames_名前の列の幅_入らない時だけ値を下の行に回す(double width, bool expected) => Sta.Run(() =>
    {
        var (grid, name, cells) = Table("Example SSD 1TB", width);

        var stacked = CardView.PlaceDriveNames(grid, [(name, cells, 0)]);

        Assert.Equal(expected, stacked);
        Assert.Equal(expected ? 4 : 1, Grid.GetColumnSpan(name));
        Assert.All(cells, c => Assert.Equal(expected ? 1 : 0, Grid.GetRow(c)));
    });

    [Fact]
    public void PlaceDriveNames_広がった後_元の1行に戻す() => Sta.Run(() =>
    {
        var (grid, name, cells) = Table("Example SSD 1TB", 250);
        CardView.PlaceDriveNames(grid, [(name, cells, 0)]);

        grid.Measure(new Size(400, double.PositiveInfinity));
        grid.Arrange(new Rect(0, 0, 400, grid.DesiredSize.Height));
        var stacked = CardView.PlaceDriveNames(grid, [(name, cells, 0)]);

        Assert.False(stacked);
        Assert.Equal(1, Grid.GetColumnSpan(name));
        Assert.All(cells, c => Assert.Equal(0, Grid.GetRow(c)));
    });
}
