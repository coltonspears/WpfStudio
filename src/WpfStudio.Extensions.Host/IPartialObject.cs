namespace WpfStudio.Extensions.Host;

/// <summary>
/// An object that <see cref="PartialObject"/> shows, seen from the other side.
/// </summary>
internal interface IPartialObject
{
    /// <summary>
    /// The object that does the work.
    /// </summary>
    object Target { get; }
}
