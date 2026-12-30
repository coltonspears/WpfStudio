using System.Windows;
using System.Windows.Threading;

namespace WpfStudio.App.Tests;

/// <summary>Runs a test of WPF controls that needs no application, on a thread of its own.</summary>
internal static class WpfTest
{
    public static async Task RunAsync(Action test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                test();
                completion.TrySetResult();
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        })
        {
            IsBackground = true,
            Name = "WPF control test"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromMinutes(1));
    }

    /// <summary>As the other one, for a test that waits: what follows an await runs on the same thread.</summary>
    public static Task RunAsync(Func<Task> test) => RunAsync(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var frame = new DispatcherFrame();
        var running = test();
        running.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.PushFrame(frame);
        running.GetAwaiter().GetResult();
    });

    /// <summary>
    /// The studio's theme, for the resources of a test's own window or element: an Application is not needed for it.
    /// </summary>
    public static ResourceDictionary Theme() =>
        (ResourceDictionary)Application.LoadComponent(new Uri("/WpfStudio;component/Resources/StudioTheme.xaml", UriKind.Relative));

    /// <summary>Lets everything that is queued on this thread run, down to and including <paramref name="priority"/>.</summary>
    public static void Settle(DispatcherPriority priority = DispatcherPriority.ContextIdle) => Dispatcher.CurrentDispatcher.Invoke(() => { }, priority);
}
