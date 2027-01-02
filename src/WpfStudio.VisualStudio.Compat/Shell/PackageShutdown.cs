namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Tells when WpfStudio closes.
/// </summary>
internal static class PackageShutdown
{
    private static readonly System.Threading.CancellationTokenSource Source = new();

    public static System.Threading.CancellationToken Token => Source.Token;

    public static void Begin()
    {
        Source.Cancel();
    }
}
