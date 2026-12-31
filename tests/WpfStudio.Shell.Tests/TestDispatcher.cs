global using static WpfStudio.Shell.Tests.TestDispatcher;
using System.Windows.Threading;

namespace WpfStudio.Shell.Tests;

/// <summary>For tests of controls, and of view models whose code waits on the dispatcher.</summary>
internal static class TestDispatcher
{
    /// <summary>Runs a test on a thread of its own with a running dispatcher, as the application's UI thread has.</summary>
    public static Task OnDispatcherAsync(Func<Task> test)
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
                    await test();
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
        })
        {
            IsBackground = true,
            Name = "Shell test dispatcher"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }
}
