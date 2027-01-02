using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Panes;

/// <summary>
/// One of WpfStudio's own panes in the automation model.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="pane">What is known about it.</param>
internal sealed class PaneWindowAutomation(IAutomation automation, KnownPane pane) : WindowAutomation(automation)
{
    /// <inheritdoc/>
    public override string Caption => pane.Name;

    /// <inheritdoc/>
    public override string Kind => "Tool";

    /// <inheritdoc/>
    public override string ObjectKind => pane.Kind;

    /// <inheritdoc/>
    public override vsWindowType Type => pane.Type;

    /// <inheritdoc/>
    public override object? Object => pane.Find(DTE);

    /// <inheritdoc/>
    public override void Activate() => Automation.Commands.RunByName(pane.Command, argument: null);

    /// <inheritdoc/>
    public override void Close(vsSaveChanges SaveChanges = vsSaveChanges.vsSaveChangesNo)
    {
        // The user decides which of WpfStudio's own panes are open.
    }
}
