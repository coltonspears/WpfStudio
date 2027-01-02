using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// Gets changes of lists that windows show to the thread of the windows.
/// </summary>
internal static class UiThread
{
    public static void Run(Action action)
    {
        if (ThreadHelper.CheckAccess())
        {
            action();
        }
        else
        {
            ThreadHelper.Generic.Invoke(action);
        }
    }
}
