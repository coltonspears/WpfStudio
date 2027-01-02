using System.Windows;
using System.Windows.Interop;
using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// The main window in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
internal sealed class MainWindowAutomation(IAutomation automation) : WindowAutomation(automation)
{
    /// <inheritdoc/>
    public override string Caption => Window?.Title ?? "WpfStudio";

    /// <inheritdoc/>
    public override string Kind => "Tool";

    /// <inheritdoc/>
    public override vsWindowType Type => vsWindowType.vsWindowTypeMainWindow;

    /// <inheritdoc/>
    public override int HWnd => Window is { } window ? (int)new WindowInteropHelper(window).Handle : 0;

    private System.Windows.Window? Window => Automation.Ide.Dialogs.OwnerWindow as System.Windows.Window;

    /// <inheritdoc/>
    public override void Activate() => Window?.Activate();

    /// <inheritdoc/>
    public override void Close(vsSaveChanges SaveChanges = vsSaveChanges.vsSaveChangesNo) => SystemCommands.CloseWindow(Window ?? new System.Windows.Window());
}
