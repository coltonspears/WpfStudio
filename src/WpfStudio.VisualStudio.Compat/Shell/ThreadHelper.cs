namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Runs code on the thread of the window.
/// </summary>
public abstract class ThreadHelper
{
    private static readonly ThreadHelper Instance = new GenericThreadHelper();
    private static Threading.JoinableTaskContext _context;

    public static ThreadHelper Generic => Instance;

    public static Threading.JoinableTaskContext JoinableTaskContext => _context ??= new Threading.JoinableTaskContext();

    public static Threading.JoinableTaskFactory JoinableTaskFactory => JoinableTaskContext.Factory;

    public static bool CheckAccess()
    {
        return JoinableTaskContext.IsOnMainThread;
    }

    public static void ThrowIfNotOnUIThread([System.Runtime.CompilerServices.CallerMemberName] string callerMemberName = "")
    {
        if (!CheckAccess())
        {
            throw WrongThread($"{callerMemberName} must be called on the UI thread.");
        }
    }

    public static void ThrowIfOnUIThread([System.Runtime.CompilerServices.CallerMemberName] string callerMemberName = "")
    {
        if (CheckAccess())
        {
            throw WrongThread($"{callerMemberName} must be called on a background thread.");
        }
    }

    public void Invoke(Action action)
    {
        JoinableTaskFactory.Run(async () =>
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync();
            action();
        });
    }

    public TResult Invoke<TResult>(Func<TResult> method)
    {
        return JoinableTaskFactory.Run(async () =>
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync();
            return method();
        });
    }

    public void BeginInvoke(Action action)
    {
        BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, action);
    }

    public void BeginInvoke(System.Windows.Threading.DispatcherPriority priority, Action action)
    {
        System.Windows.Threading.Dispatcher.FromThread(JoinableTaskContext.MainThread)?.BeginInvoke(priority, action);
    }

    internal static void UseContext(Threading.JoinableTaskContext context)
    {
        _context = context;
    }

    private static Exception WrongThread(string message)
    {
        // The error that Visual Studio raises too, which extensions may look for.
        const int wrongThread = unchecked((int)0x8001010E);
        var error = System.Runtime.InteropServices.Marshal.GetExceptionForHR(wrongThread);
        error.Data["Call"] = message;
        return error;
    }
}
