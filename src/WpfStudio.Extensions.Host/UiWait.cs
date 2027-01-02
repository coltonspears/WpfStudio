using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// Waits on the UI thread for work that itself needs the UI thread.
/// </summary>
internal static class UiWait
{
    /// <summary>
    /// Runs work to its end. The window goes on handling its messages meanwhile, as it does in Visual Studio when an extension calls it this way.
    /// </summary>
    /// <param name="start">Starts the work.</param>
    public static void For(Func<Task> start)
    {
        var before = SynchronizationContext.Current;
        var frame = new DispatcherFrame();
        ExceptionDispatchInfo? fault = null;
        try
        {
            // An extension may call from a context of its own, which would hold back what follows each await until the call is over.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            _ = RunAsync();
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        fault?.Throw();

        async Task RunAsync()
        {
            try
            {
                await start();
            }
            catch (Exception error)
            {
                fault = ExceptionDispatchInfo.Capture(error);
            }
            finally
            {
                frame.Continue = false;
            }
        }
    }

    /// <summary>
    /// Runs work to its end.
    /// </summary>
    /// <typeparam name="T">What the work gives.</typeparam>
    /// <param name="start">Starts the work.</param>
    /// <returns>Its result.</returns>
    public static T? For<T>(Func<Task<T>> start)
    {
        T? result = default;

        // With an expression as its body the lambda would give the result back, and this very method would be chosen again.
        For(async () =>
        {
            result = await start();
        });

        return result;
    }
}
