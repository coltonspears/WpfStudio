using Microsoft.VisualStudio;
using Microsoft.VisualStudio.TextManager.Interop;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// Finds editors and goes to places in them.
/// </summary>
/// <param name="views">The editors.</param>
/// <param name="documents">The open documents.</param>
internal sealed class TextManagerService(Lazy<ITextViews> views, IRunningDocuments documents) : IVsTextManager, IVsTextManager2
{
    /// <inheritdoc/>
    public int GetActiveView(int fMustHaveFocus, IVsTextBuffer? pBuffer, out IVsTextView? ppView)
    {
        // A buffer asks for an editor that shows it, whether or not it is the one in use.
        ppView = pBuffer is TextDocumentData data && documents.Active?.Document != data.Document
            ? views.Value.Of(data.Document.Path).FirstOrDefault()
            : views.Value.Active;

        return ppView is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetActiveView2(int fMustHaveFocus, IVsTextBuffer? pBuffer, uint grfIncludeViewFrameType, out IVsTextView? ppView) => GetActiveView(fMustHaveFocus, pBuffer, out ppView);

    /// <inheritdoc/>
    public int NavigateToLineAndColumn(IVsTextBuffer pBuffer, ref Guid guidDocViewType, int iStartRow, int iStartIndex, int iEndRow, int iEndIndex)
    {
        if (pBuffer is not TextDocumentData data
            || data.GetPositionOfLineIndex(iStartRow, iStartIndex, out var start) != VSConstants.S_OK
            || data.GetPositionOfLineIndex(iEndRow, iEndIndex, out var end) != VSConstants.S_OK)
        {
            return VSConstants.E_INVALIDARG;
        }

        return NavigateToPosition(pBuffer, ref guidDocViewType, start, end - start);
    }

    /// <inheritdoc/>
    public int NavigateToLineAndColumn2(IVsTextBuffer pBuffer, ref Guid guidDocViewType, int iStartRow, int iStartIndex, int iEndRow, int iEndIndex, uint grfIncludeViewFrameType) =>
        NavigateToLineAndColumn(pBuffer, ref guidDocViewType, iStartRow, iStartIndex, iEndRow, iEndIndex);

    /// <inheritdoc/>
    public int NavigateToPosition(IVsTextBuffer pBuffer, ref Guid guidDocViewType, int iPos, int iLen)
    {
        if (pBuffer is not TextDocumentData data)
        {
            return VSConstants.E_INVALIDARG;
        }

        documents.Of(data.Document).Frame.Show();
        data.Document.Select(iPos, iLen);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int NavigateToPosition2(IVsTextBuffer pBuffer, ref Guid guidDocViewType, int iPos, int iLen, uint grfIncludeViewFrameType) =>
        NavigateToPosition(pBuffer, ref guidDocViewType, iPos, iLen);
}
