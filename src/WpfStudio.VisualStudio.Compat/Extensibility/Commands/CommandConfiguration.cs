namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// What an extension says about a command.
/// </summary>
public sealed record CommandConfiguration : BaseCommandConfiguration
{
    public CommandConfiguration(string displayName)
        : base(displayName)
    {
    }

    public string TooltipText { get; set; }

    public CommandIconConfiguration Icon { get; set; }

    public CommandFlags Flags { get; set; }

    public CommandShortcutConfiguration[] Shortcuts { get; set; }

    public ActivationConstraint EnabledWhen { get; set; }

    public ActivationConstraint VisibleWhen { get; set; }
}
