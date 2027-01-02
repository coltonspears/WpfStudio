using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// Goes through the numbers of open files.
/// </summary>
/// <param name="cookies">The numbers.</param>
internal sealed class DocumentEnumerator(IReadOnlyList<uint> cookies) : ListEnumerator<uint>(cookies), IEnumRunningDocuments
{
    private readonly IReadOnlyList<uint> _cookies = cookies;

    /// <inheritdoc/>
    public int Clone(out IEnumRunningDocuments ppenum)
    {
        ppenum = new DocumentEnumerator(_cookies) { Position = Position };

        return VSConstants.S_OK;
    }
}
