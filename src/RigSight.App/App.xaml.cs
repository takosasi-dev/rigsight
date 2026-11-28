// アプリの入れ物(資源の読み込みだけ)。起動の手順は Program.Main から Host/AppHost を呼ぶ。
// ここに起動の処理を書かない(撮影や試験が、この入れ物だけを作って資源を使うため)。
using System.Windows;

namespace RigSight.App;

public partial class App : Application
{
}
