namespace WpfStudio.Extensions.Host;

/// <summary>
/// Where the host keeps what belongs to extensions.
/// </summary>
public sealed class ExtensionHostOptions
{
    /// <summary>
    /// The folder for the settings, logs and data of extensions.
    /// </summary>
    public string Data { get; set; } = "";
}
