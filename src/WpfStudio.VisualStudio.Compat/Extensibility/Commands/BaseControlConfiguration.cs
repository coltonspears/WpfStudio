namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// What an extension says about a control.
/// </summary>
public abstract record BaseControlConfiguration
{
    /// <summary>
    /// Begins with its text.
    /// </summary>
    /// <param name="displayName">The text, or %name% for one from the extension's files.</param>
    protected BaseControlConfiguration(string displayName)
    {
        DisplayName = displayName;
    }

    public string DisplayName { get; }

    public CommandPlacement[] Placements { get; set; }
}
