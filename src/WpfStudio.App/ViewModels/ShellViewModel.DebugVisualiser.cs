using WpfStudio.App.Features.DebugVisualiser;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>The overlay that shows a debugger value whole, opened by a value row's View button in the Debugger pane.</summary>
public sealed partial class ShellViewModel : IDebugVisualiserHost
{
    /// <summary>
    /// Made when the main window binds its overlay host, before the Debugger pane can show a View button, and listening
    /// for the pane's requests from then on. Nothing is read until a value is opened.
    /// </summary>
    public DebugVisualiserViewModel DebugVisualiser => field ??= new(this, Messenger);

    IClipboardService IDebugVisualiserHost.Clipboard => _clipboard;
    IFileDialogService IDebugVisualiserHost.Files => _files;
    void IDebugVisualiserHost.ReportStatus(string status) => Status = status;

    void IDebugVisualiserHost.VisualiserOverlayChanged(bool isOpen)
    {
        UpdateDesignerOverlay();
        if (isOpen) Designer.IsOverlayOpen = true;
    }
}
