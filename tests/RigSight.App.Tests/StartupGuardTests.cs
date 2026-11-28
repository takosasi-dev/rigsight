// アプリの入れ物(App)を作っただけで起動の手順が走らないことを守る試験。
// WPF は入れ物を作ると、後で OnStartup を呼ぶ。そこに起動の手順を書くと、撮影や試験でも管理者の確認の窓が出てしまう。
using System.Reflection;
using System.Windows;

namespace RigSight.App.Tests;

public sealed class StartupGuardTests
{
    [Theory]
    [InlineData("OnStartup")]
    [InlineData("OnActivated")]
    [InlineData("OnLoadCompleted")]
    public void App_起動の手順を入れ物の中に書いていない_上書きが無い(string method)
    {
        var declared = typeof(RigSight.App.App).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.Null(declared);
    }

    [Fact]
    public void App_入口は専用の_Main_で_入れ物の定義から作られた物ではない()
    {
        var entry = typeof(RigSight.App.App).Assembly.EntryPoint;
        Assert.NotNull(entry);
        Assert.Equal("RigSight.App.Program", entry!.DeclaringType!.FullName);
        Assert.False(typeof(Application).IsAssignableFrom(entry.DeclaringType));
    }
}
