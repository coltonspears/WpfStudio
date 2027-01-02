namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Brings services that extensions can ask for.
/// </summary>
public interface IServiceSource
{
    /// <summary>
    /// The services.
    /// </summary>
    IEnumerable<ProvidedService> Services { get; }
}
