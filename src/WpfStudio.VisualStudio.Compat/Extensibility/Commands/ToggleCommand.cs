namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// A command with a check mark.
/// </summary>
public abstract class ToggleCommand : Command
{
    protected ToggleCommand()
    {
    }

    protected ToggleCommand(VisualStudioExtensibility extensibility)
        : base(extensibility)
    {
    }

    public bool IsChecked
    {
        get;
        set => Set(ref field, value, nameof(IsChecked));
    }
}
