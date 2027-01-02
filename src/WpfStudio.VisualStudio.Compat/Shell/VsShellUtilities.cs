using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Short ways to common jobs.
/// </summary>
public static class VsShellUtilities
{
    public static System.Threading.CancellationToken ShutdownToken => PackageShutdown.Token;

    public static bool ShellIsShuttingDown => ShutdownToken.IsCancellationRequested;

    public static void LogError(string source, string error)
    {
        ActivityLog.LogError(source, error);
    }

    public static DBGMODE GetDebugMode(IServiceProvider serviceProvider)
    {
        var mode = new DBGMODE[1];
        (ServiceProvider.GlobalProvider.GetService(typeof(SVsShellDebugger)) as IVsDebugger)?.GetMode(mode);

        return mode[0];
    }

    public static IVsTextView GetTextView(IVsWindowFrame windowFrame)
    {
        ErrorHandler.ThrowOnFailure(windowFrame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out var content));
        if (content is not IVsCodeWindow window)
        {
            return null;
        }

        // A file has no view until its editor has been on the screen.
        return ErrorHandler.Succeeded(window.GetPrimaryView(out var view)) ? view : null;
    }

    public static int ShowMessageBox(IServiceProvider serviceProvider, string message, string title, OLEMSGICON icon, OLEMSGBUTTON msgButton, OLEMSGDEFBUTTON defaultButton)
    {
        var shell = (IVsUIShell)ServiceProvider.GlobalProvider.GetService(typeof(SVsUIShell));
        var id = Guid.Empty;
        ErrorHandler.ThrowOnFailure(shell.ShowMessageBox(0, ref id, title, message, string.Empty, 0, msgButton, defaultButton, icon, 0, out var result));
        return result;
    }

    public static void OpenDocument(IServiceProvider provider, string path)
    {
        OpenDocument(provider, path, Guid.Empty, out _, out _, out _);
    }

    public static void OpenDocument(IServiceProvider provider, string fullPath, Guid logicalView, out IVsUIHierarchy hierarchy, out uint itemID, out IVsWindowFrame windowFrame)
    {
        var open = (IVsUIShellOpenDocument)ServiceProvider.GlobalProvider.GetService(typeof(SVsUIShellOpenDocument));
        ErrorHandler.ThrowOnFailure(open.OpenDocumentViaProject(fullPath, ref logicalView, out _, out hierarchy, out itemID, out windowFrame));
        windowFrame?.Show();
    }

    public static void OpenDocument(
        IServiceProvider provider,
        string fullPath,
        Guid logicalView,
        out IVsUIHierarchy hierarchy,
        out uint itemID,
        out IVsWindowFrame windowFrame,
        out IVsTextView view)
    {
        OpenDocument(provider, fullPath, logicalView, out hierarchy, out itemID, out windowFrame);
        view = windowFrame is null ? null : GetTextView(windowFrame);
    }

    // WpfStudio has one editor for each kind of file, so the kind that is asked for changes nothing.
    public static IVsWindowFrame OpenDocumentWithSpecificEditor(IServiceProvider provider, string fullPath, Guid editorType, Guid logicalView)
    {
        OpenDocumentWithSpecificEditor(provider, fullPath, editorType, logicalView, out _, out _, out var windowFrame);

        return windowFrame;
    }

    public static void OpenDocumentWithSpecificEditor(IServiceProvider provider, string fullPath, Guid editorType, Guid logicalView, out IVsUIHierarchy hierarchy, out uint itemID, out IVsWindowFrame windowFrame)
    {
        OpenDocument(provider, fullPath, logicalView, out hierarchy, out itemID, out windowFrame);
    }

    public static bool IsDocumentOpen(IServiceProvider provider, string fullPath, Guid logicalView, out IVsUIHierarchy hierarchy, out uint itemID, out IVsWindowFrame windowFrame)
    {
        var open = (IVsUIShellOpenDocument)ServiceProvider.GlobalProvider.GetService(typeof(SVsUIShellOpenDocument));
        var items = new uint[1];
        ErrorHandler.ThrowOnFailure(open.IsDocumentOpen(null, VSConstants.VSITEMID_NIL, fullPath, ref logicalView, 0, out hierarchy, items, out windowFrame, out var isOpen));
        itemID = items[0];
        return isOpen != 0;
    }

    public static void OpenSystemBrowser(string url)
    {
        var browser = (IVsWebBrowsingService)ServiceProvider.GlobalProvider.GetService(typeof(SVsWebBrowsingService));
        browser.Navigate(url, 0, out _);
    }

    public static bool IsSolutionBuilding(IServiceProvider provider)
    {
        return UIContext.FromUIContextGuid(VSConstants.UICONTEXT.SolutionBuilding_guid).IsActive;
    }
}
