using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// An open text file in the older form that counts in lines.
/// </summary>
/// <param name="document">The document.</param>
/// <param name="documents">Saves it.</param>
internal class TextDocumentData(IIdeDocument document, IIdeDocuments documents) : DocumentData(document, documents), IVsTextLines, IVsUserData, IPersistFileFormat
{
    private readonly DocumentLines _lines = new(document);
    private readonly Dictionary<Guid, object?> _values = [];

    /// <inheritdoc/>
    public int GetLanguageServiceID(out Guid pguidLangService)
    {
        pguidLangService = Guid.Empty;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetLanguageServiceID(ref Guid guidLangService) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int GetLastLineIndex(out int piLine, out int piIndex)
    {
        piLine = _lines.Count - 1;
        piIndex = _lines.LengthOf(piLine);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetLengthOfLine(int iLine, out int piLength)
    {
        var exists = iLine >= 0 && iLine < _lines.Count;
        piLength = exists ? _lines.LengthOf(iLine) : 0;

        return exists ? VSConstants.S_OK : VSConstants.E_INVALIDARG;
    }

    /// <inheritdoc/>
    public int GetLineCount(out int piLineCount)
    {
        piLineCount = _lines.Count;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetLineIndexOfPosition(int iPosition, out int piLine, out int piColumn)
    {
        piLine = 0;
        piColumn = 0;
        if (iPosition < 0 || iPosition > _lines.Text.Length)
        {
            return VSConstants.E_INVALIDARG;
        }

        piLine = _lines.LineOf(iPosition);
        piColumn = iPosition - _lines.StartOf(piLine);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetPositionOfLine(int iLine, out int piPosition) => GetPositionOfLineIndex(iLine, 0, out piPosition);

    /// <inheritdoc/>
    public int GetPositionOfLineIndex(int iLine, int iIndex, out int piPosition)
    {
        var position = _lines.PositionOf(iLine, iIndex);
        piPosition = position ?? 0;

        return position is null ? VSConstants.E_INVALIDARG : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetSize(out int piLength)
    {
        piLength = _lines.Text.Length;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetStateFlags(out uint pdwReadOnlyFlags)
    {
        var flags = (Document.IsReadOnly ? BUFFERSTATEFLAGS.BSF_USER_READONLY : 0) | (Document.IsDirty ? BUFFERSTATEFLAGS.BSF_MODIFIED : 0);
        pdwReadOnlyFlags = (uint)flags;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public virtual int SetStateFlags(uint dwReadOnlyFlags) => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public virtual int InitializeContent(string pszText, int iLength) => VSConstants.E_UNEXPECTED;

    /// <inheritdoc/>
    public int LockBuffer() => VSConstants.S_OK;

    /// <inheritdoc/>
    public int LockBufferEx(uint dwFlags) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int UnlockBuffer() => VSConstants.S_OK;

    /// <inheritdoc/>
    public int UnlockBufferEx(uint dwFlags) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int Reload(int fUndoable) => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public int CanReplaceLines(int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, int iNewLen) => Document.IsReadOnly ? VSConstants.S_FALSE : VSConstants.S_OK;

    /// <inheritdoc/>
    public int CreateEditPoint(int iLine, int iIndex, out object? ppEditPoint)
    {
        ppEditPoint = null;

        return VSConstants.E_NOTIMPL;
    }

    /// <inheritdoc/>
    public int GetLineText(int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, out string pbstrBuf)
    {
        pbstrBuf = "";
        if (_lines.PositionOf(iStartLine, iStartIndex) is not { } start || _lines.PositionOf(iEndLine, iEndIndex) is not { } end || end < start)
        {
            return VSConstants.E_INVALIDARG;
        }

        pbstrBuf = _lines.Text[start..end];

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetPairExtents(TextSpan[] pSpanIn, TextSpan[] pSpanOut) => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public int ReloadLines(int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, nint pszText, int iNewLen, TextSpan[]? pChangedSpan) =>
        ReplaceLines(iStartLine, iStartIndex, iEndLine, iEndIndex, pszText, iNewLen, pChangedSpan);

    /// <inheritdoc/>
    public int ReplaceLinesEx(uint dwFlags, int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, nint pszText, int iNewLen, TextSpan[]? pChangedSpan) =>
        ReplaceLines(iStartLine, iStartIndex, iEndLine, iEndIndex, pszText, iNewLen, pChangedSpan);

    /// <inheritdoc/>
    public int ReplaceLines(int iStartLine, int iStartIndex, int iEndLine, int iEndIndex, nint pszText, int iNewLen, TextSpan[]? pChangedSpan)
    {
        if (_lines.PositionOf(iStartLine, iStartIndex) is not { } start || _lines.PositionOf(iEndLine, iEndIndex) is not { } end || end < start)
        {
            return VSConstants.E_INVALIDARG;
        }

        if (Document.IsReadOnly)
        {
            return VSConstants.E_FAIL;
        }

        var text = pszText == 0 || iNewLen == 0 ? "" : Marshal.PtrToStringUni(pszText, iNewLen);
        Document.Edit([new DocumentEdit(start, end - start, text)]);
        if (pChangedSpan is [_, ..])
        {
            var last = _lines.LineOf(start + text.Length);
            pChangedSpan[0] = new TextSpan
            {
                iStartLine = iStartLine,
                iStartIndex = iStartIndex,
                iEndLine = last,
                iEndIndex = start + text.Length - _lines.StartOf(last)
            };
        }

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int UnadviseTextLinesEvents(uint dwCookie) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int GetData(ref Guid riidKey, out object? pvtData) => _values.TryGetValue(riidKey, out pvtData) ? VSConstants.S_OK : VSConstants.E_FAIL;

    /// <inheritdoc/>
    public int SetData(ref Guid riidKey, object? vtData)
    {
        _values[riidKey] = vtData;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetClassID(out Guid pClassID) => GetGuidEditorType(out pClassID);

    /// <inheritdoc/>
    public int IsDirty(out int pfIsDirty) => IsDocDataDirty(out pfIsDirty);

    /// <inheritdoc/>
    public int InitNew(uint nFormatIndex) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int Load(string pszFilename, uint grfMode, int fReadOnly) => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public int Save(string? pszFilename, int fRemember, uint nFormatIndex) => SaveDocData(VSSAVEFLAGS.VSSAVE_Save, out _, out _);

    /// <inheritdoc/>
    public int SaveCompleted(string pszFilename) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int GetCurFile(out string ppszFilename, out uint pnFormatIndex)
    {
        ppszFilename = Document.Path;
        pnFormatIndex = 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetFormatList(out string ppszFormatList)
    {
        ppszFormatList = "";

        return VSConstants.S_OK;
    }
}
