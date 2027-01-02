namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// What was active as the user started something.
/// </summary>
public interface IClientContext
{
    VisualStudioExtensibility Extensibility { get; }

    /// <summary>
    /// One thing that is known, by its key. Empty when it isn't.
    /// </summary>
    /// <param name="category">The key.</param>
    string this[string category] { get; }
}
