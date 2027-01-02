namespace Microsoft.VisualStudio.Extensibility.Hosting;

/// <summary>
/// What the object that is being made right now belongs to. The bases of extensions' classes take it from here when the class has a
/// constructor without parameters.
/// </summary>
internal sealed class Creation : IDisposable
{
    [ThreadStatic]
    private static Creation s_current;

    private readonly Creation _before;

    /// <summary>
    /// Begins, until it is disposed of.
    /// </summary>
    public Creation(ExtensionCore extension, VisualStudioExtensibility extensibility)
    {
        _before = s_current;
        Extension = extension;
        Extensibility = extensibility;
        s_current = this;
    }

    public static Creation Current => s_current;

    public ExtensionCore Extension { get; }

    public VisualStudioExtensibility Extensibility { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        s_current = _before;
    }
}
