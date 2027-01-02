namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// What an extension says about a command.
/// </summary>
public record BaseCommandConfiguration : BaseControlConfiguration
{
    public BaseCommandConfiguration(string displayName)
        : base(displayName)
    {
    }

    public ClientContextCategory[] ClientContexts { get; set; }
}
