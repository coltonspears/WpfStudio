using System.Windows.Threading;
using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// One UI thread for a test that drives a view model the way the application does: a dispatcher thread, the
/// application's <see cref="UiDispatcher"/> over it, and the test's own awaits resuming on it. Work the view model posts
/// from a background thread waits its turn there instead of running at the same time as the test, as it does with
/// <see cref="InlineDispatcher"/>.
/// </summary>
internal static class UiThread
{
    public static Task RunAsync(Func<IUiDispatcher, Task> test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await test(new UiDispatcher(dispatcher));
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }
}
