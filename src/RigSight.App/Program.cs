// exe の入口。アプリの入れ物(App)を作ってから、起動の手順(AppHost)を呼ぶ。
// 起動の手順を App の中(OnStartup)に置かないのは、撮影や試験が App を作っただけで管理者の確認まで走らないようにするため。
using RigSight.App.Host;

namespace RigSight.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new App();
        app.InitializeComponent();
        var host = new AppHost(app);
        return host.Start(args) ? app.Run() : 0;
    }
}
