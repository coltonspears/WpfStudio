using System.Windows;
using System.Windows.Threading;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The one UI thread of the tests. Visual Studio's classes keep much of their state for the whole process, and so do the stand-ins.
/// </summary>
public sealed class UiThread : IDisposable
{
    private readonly Dispatcher _dispatcher;

    /// <summary>
    /// Starts the thread with an application on it.
    /// </summary>
    public UiThread()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "UI thread of the extension tests"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _dispatcher = ready.Task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Runs a test on the thread.
    /// </summary>
    /// <param name="test">The test.</param>
    public Task RunAsync(Func<Task> test) => _dispatcher.InvokeAsync(test).Task.Unwrap().WaitAsync(TimeSpan.FromMinutes(1));

    /// <inheritdoc/>
    public void Dispose() => _dispatcher.InvokeShutdown();
}
