using System.Windows;
using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// A window in the looks of the IDE.
/// </summary>
public class DialogWindow : DialogWindowBase
{
    public DialogWindow()
    {
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, VsBrushes.ToolWindowBackgroundKey);
        SetResourceReference(ForegroundProperty, VsBrushes.ToolWindowTextKey);
    }

    public DialogWindow(string helpTopic)
        : this()
    {
    }

    public bool? ShowModal()
    {
        Owner ??= ServiceProvider.Host?.OwnerWindow;

        return ShowDialog();
    }
}
