using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// A window in which nothing is open.
/// </summary>
internal sealed class NoDocuments : IRunningDocuments
{
    /// <inheritdoc/>
    public IReadOnlyList<RunningDocument> All => [];

    /// <inheritdoc/>
    public RunningDocument? Active => null;

    /// <inheritdoc/>
    public RunningDocument? Find(uint cookie) => null;

    /// <inheritdoc/>
    public RunningDocument? Find(string path) => null;

    /// <inheritdoc/>
    public RunningDocument Of(IIdeDocument document) => throw new InvalidOperationException("Nothing is open.");

    /// <inheritdoc/>
    public RunningDocument? Open(string path) => null;

    /// <inheritdoc/>
    public int Add(IVsRunningDocTableEvents? listener, out uint cookie)
    {
        cookie = 1;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int Remove(uint cookie) => VSConstants.S_OK;
}
