namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// Keeps the tests that run extensions one after the other, on one UI thread.
/// </summary>
[CollectionDefinition(Name)]
public sealed class HostCollection : ICollectionFixture<UiThread>
{
    /// <summary>
    /// The collection's name.
    /// </summary>
    public const string Name = "Extension host";
}
