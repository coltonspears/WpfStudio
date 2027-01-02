namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A page under Tools, Options.
/// </summary>
/// <param name="Category">The heading it belongs to.</param>
/// <param name="Name">Its name.</param>
/// <param name="Package">The package that creates it.</param>
/// <param name="Page">The GUID of its class.</param>
public sealed record OptionsPageRegistration(string Category, string Name, Guid Package, Guid Page);
