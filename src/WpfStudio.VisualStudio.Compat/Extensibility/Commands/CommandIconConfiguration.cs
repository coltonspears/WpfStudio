namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// The icon of a command.
/// </summary>
public sealed record CommandIconConfiguration
{
    public CommandIconConfiguration(ImageMoniker icon, IconSettings settings)
    {
        Icon = icon;
        IconSettings = settings;
    }

    public string IconName => Icon.ToString();

    public IconSettings IconSettings { get; }

    internal ImageMoniker Icon { get; }
}
