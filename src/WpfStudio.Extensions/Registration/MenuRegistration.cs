namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A package's menu table.
/// </summary>
/// <param name="Package">The package.</param>
/// <param name="ResourceName">The name of the table among the package's resources.</param>
/// <param name="Version">The number the publisher raises when the table changes.</param>
public sealed record MenuRegistration(Guid Package, string ResourceName, int Version);
