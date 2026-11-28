// WPF の型を使うテストを STA のスレッドで走らせる小さな道具。例外はテストのスレッドへ投げ直す。
using System.Runtime.ExceptionServices;

namespace RigSight.App.Tests;

internal static class Sta
{
    public static void Run(Action action)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
#pragma warning disable CA1031 // 握りつぶさず、テストのスレッドで投げ直す
            catch (Exception ex)
#pragma warning restore CA1031
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }
}
