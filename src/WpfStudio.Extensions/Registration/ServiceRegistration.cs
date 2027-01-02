namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A service that a package offers to others.
/// </summary>
/// <param name="Id">The service's GUID.</param>
/// <param name="Package">The package that provides it.</param>
/// <param name="Name">The service's name.</param>
public sealed record ServiceRegistration(Guid Id, Guid Package, string Name);
