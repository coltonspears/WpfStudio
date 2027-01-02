namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Sent the first time an extension asks for a service that WpfStudio doesn't have.
/// </summary>
/// <param name="Name">The service's full name.</param>
public sealed record ServiceMissingMessage(string Name);
