using System.Windows.Threading;

namespace WpfStudio.Extensions.Host.Editing.Tags;

/// <summary>
/// Calls on the thread of the window.
/// </summary>
internal static class DispatcherEx
{
    /// <summary>
    /// Runs something at once when this is the window's thread already, or else when it gets round to it.
    /// </summary>
    /// <param name="dispatcher">The window's thread.</param>
    /// <param name="action">What to run.</param>
    public static void InvokeIfNeeded(this Dispatcher dispatcher, Action action)
    {
        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _ = dispatcher.InvokeAsync(action);
        }
    }
}
