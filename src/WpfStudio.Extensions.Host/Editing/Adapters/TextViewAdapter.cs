using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensions.Host.Editing.Commands;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Adapters;

/// <summary>
/// An editor in its older form.
/// </summary>
/// <param name="starter">Opens the editor once its extension says what it shows. Null for the editor of a file, which is open already.</param>
internal sealed class TextViewAdapter(IViewStarter? starter = null) : IVsTextView, IVsUserData, IOleCommandTarget
{
    private const int VerticalBar = 1;

    private readonly Dictionary<Guid, object?> _values = [];
    private IVsTextLines? _lines;
    private CommandChain? _chain;

    /// <summary>
    /// The editor. Null until it is open.
    /// </summary>
    public EditorView? View { get; private set; }

    private EditorView Shown => View ?? throw NotOpen();

    private IVsTextLines Lines => _lines ?? throw NotOpen();

    private CommandChain Chain => _chain ?? throw NotOpen();

    /// <summary>
    /// The editor is open.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="lines">Its text in the older form.</param>
    /// <param name="chain">The extensions that watch its commands.</param>
    public void Attach(EditorView view, IVsTextLines lines, CommandChain chain)
    {
        View = view;
        _lines = lines;
        _chain = chain;
    }

    /// <inheritdoc/>
    public int Initialize(IVsTextLines? pBuffer, nint hwndParent, uint InitFlags, INITVIEW[]? pInitView)
    {
        if (starter is null || View is not null)
        {
            return VSConstants.E_UNEXPECTED;
        }

        var look = pInitView is [var first, ..] ? first : default;

        return pBuffer is not null && starter.Start(this, pBuffer, (TextViewInitFlags)InitFlags, look) ? VSConstants.S_OK : VSConstants.E_INVALIDARG;
    }

    /// <inheritdoc/>
    public int AddCommandFilter(IOleCommandTarget pNewCmdTarg, out IOleCommandTarget ppNextCmdTarg)
    {
        ppNextCmdTarg = Chain.Add(pNewCmdTarg);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int RemoveCommandFilter(IOleCommandTarget pCmdTarg) => Chain.Remove(pCmdTarg) ? VSConstants.S_OK : VSConstants.E_FAIL;

    /// <inheritdoc/>
    public int CenterColumns(int iLine, int iLeftCol, int iColCount) => EnsureSpanVisible(new TextSpan
    {
        iStartLine = iLine,
        iStartIndex = iLeftCol,
        iEndLine = iLine,
        iEndIndex = iLeftCol + iColCount
    });

    /// <inheritdoc/>
    public int CenterLines(int iTopLine, int iCount) => Show(new TextSpan { iStartLine = iTopLine, iEndLine = iTopLine + Math.Max(0, iCount - 1) }, EnsureSpanVisibleOptions.AlwaysCenter);

    /// <inheritdoc/>
    public int EnsureSpanVisible(TextSpan span) => Show(span, EnsureSpanVisibleOptions.None);

    /// <inheritdoc/>
    public int ClearSelection(int fMoveToAnchor)
    {
        if (fMoveToAnchor != 0)
        {
            Shown.Caret.MoveTo(Shown.Selection.AnchorPoint);
        }

        Shown.Selection.Clear();

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int CloseView()
    {
        // The editor of a file is the user's to close.
        if (starter is null)
        {
            return VSConstants.E_NOTIMPL;
        }

        View?.Close();

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetBuffer(out IVsTextLines ppBuffer)
    {
        ppBuffer = Lines;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetBuffer(IVsTextLines pBuffer) => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public int GetCaretPos(out int piLine, out int piColumn)
    {
        (piLine, piColumn) = PlaceOf(Shown.Caret.Position.BufferPosition);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetCaretPos(int iLine, int iColumn)
    {
        if (Find(iLine, iColumn) is not { } point)
        {
            return VSConstants.E_INVALIDARG;
        }

        Shown.Caret.MoveTo(point);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int PositionCaretForEditing(int iLine, int cIndentLevels) => SetCaretPos(iLine, cIndentLevels * Shown.Area.Options.IndentationSize);

    /// <inheritdoc/>
    public int GetLineAndColumn(int iPos, out int piLine, out int piIndex) => Lines.GetLineIndexOfPosition(iPos, out piLine, out piIndex);

    /// <inheritdoc/>
    public int GetNearestPosition(int iLine, int iCol, out int piPos, out int piVirtualSpaces)
    {
        piVirtualSpaces = 0;

        return Lines.GetPositionOfLineIndex(iLine, iCol, out piPos);
    }

    /// <inheritdoc/>
    public int GetLineHeight(out int piLineHeight)
    {
        piLineHeight = (int)Math.Ceiling(Shown.LineHeight);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetPointOfLineColumn(int iLine, int iCol, POINT[] ppt)
    {
        if (Find(iLine, iCol) is not { } point || ppt is not [_, ..])
        {
            return VSConstants.E_INVALIDARG;
        }

        var bounds = Shown.GetTextViewLineContainingBufferPosition(point).GetCharacterBounds(point);
        ppt[0] = new POINT { x = (int)(bounds.Left - Shown.ViewportLeft), y = (int)(bounds.Top - Shown.ViewportTop) };

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetScrollInfo(int iBar, out int piMinUnit, out int piMaxUnit, out int piVisibleUnits, out int piFirstVisibleUnit)
    {
        var isVertical = iBar == VerticalBar;
        var unit = isVertical ? Shown.LineHeight : Shown.Area.TextView.WideSpaceWidth;
        piMinUnit = 0;
        piMaxUnit = isVertical ? Shown.TextSnapshot.LineCount : (int)(Shown.MaxTextRightCoordinate / unit);
        piVisibleUnits = (int)((isVertical ? Shown.ViewportHeight : Shown.ViewportWidth) / unit);
        piFirstVisibleUnit = (int)((isVertical ? Shown.ViewportTop : Shown.ViewportLeft) / unit);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetScrollPosition(int iBar, int iFirstVisibleUnit)
    {
        if (iBar == VerticalBar)
        {
            return SetTopLine(iFirstVisibleUnit);
        }

        Shown.ViewportLeft = iFirstVisibleUnit * Shown.Area.TextView.WideSpaceWidth;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetTopLine(int iBaseLine)
    {
        if (Find(iBaseLine, 0) is not { } point)
        {
            return VSConstants.E_INVALIDARG;
        }

        Shown.DisplayTextLineContainingBufferPosition(point, 0, ViewRelativePosition.Top);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetSelectedText(out string pbstrText)
    {
        pbstrText = Shown.Editor.SelectedText;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetSelection(out int piAnchorLine, out int piAnchorCol, out int piEndLine, out int piEndCol)
    {
        (piAnchorLine, piAnchorCol) = PlaceOf(Shown.Selection.AnchorPoint.Position);
        (piEndLine, piEndCol) = PlaceOf(Shown.Selection.ActivePoint.Position);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetSelection(int iAnchorLine, int iAnchorCol, int iEndLine, int iEndCol)
    {
        if (Find(iAnchorLine, iAnchorCol) is not { } anchor || Find(iEndLine, iEndCol) is not { } active)
        {
            return VSConstants.E_INVALIDARG;
        }

        Shown.Selection.Select(new VirtualSnapshotPoint(anchor), new VirtualSnapshotPoint(active));
        Shown.Caret.MoveTo(active);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public TextSelMode GetSelectionMode() => Shown.Selection.Mode == TextSelectionMode.Box ? TextSelMode.SM_BOX : TextSelMode.SM_STREAM;

    /// <inheritdoc/>
    public int SetSelectionMode(TextSelMode iSelMode)
    {
        Shown.Selection.Mode = iSelMode == TextSelMode.SM_BOX ? TextSelectionMode.Box : TextSelectionMode.Stream;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetSelectionSpan(TextSpan[] pSpan)
    {
        if (pSpan is not [_, ..])
        {
            return VSConstants.E_INVALIDARG;
        }

        pSpan[0] = SpanOf(Shown.Selection.StreamSelectionSpan.SnapshotSpan);

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetTextStream(int iTopLine, int iTopCol, int iBottomLine, int iBottomCol, out string pbstrText) =>
        Lines.GetLineText(iTopLine, iTopCol, iBottomLine, iBottomCol, out pbstrText);

    /// <inheritdoc/>
    public nint GetWindowHandle() => System.Windows.PresentationSource.FromVisual(Shown.Editor) is System.Windows.Interop.HwndSource source ? source.Handle : 0;

    /// <inheritdoc/>
    public int GetWordExtent(int iLine, int iCol, uint dwFlags, TextSpan[] pSpan)
    {
        if (Find(iLine, iCol) is not { } point || pSpan is not [_, ..])
        {
            return VSConstants.E_INVALIDARG;
        }

        var text = Shown.TextSnapshot;
        var start = point.Position;
        var end = start;
        while (start > 0 && IsPartOfWord(text[start - 1]))
        {
            start--;
        }

        while (end < text.Length && IsPartOfWord(text[end]))
        {
            end++;
        }

        pSpan[0] = SpanOf(new SnapshotSpan(text, Span.FromBounds(start, end)));

        return end > start ? VSConstants.S_OK : VSConstants.S_FALSE;
    }

    /// <inheritdoc/>
    public int HighlightMatchingBrace(uint dwFlags, uint cSpans, TextSpan[] rgBaseSpans) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int ReplaceTextOnLine(int iLine, int iStartCol, int iCharsToReplace, string pszNewText, int iNewLen)
    {
        if (Find(iLine, iStartCol) is not { } start || start.Position + iCharsToReplace > Shown.TextSnapshot.Length)
        {
            return VSConstants.E_INVALIDARG;
        }

        return Shown.TextBuffer.Replace(new Span(start, iCharsToReplace), pszNewText[..Math.Min(iNewLen, pszNewText.Length)]) is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SendExplicitFocus() => Shown.Area.Focus() ? VSConstants.S_OK : VSConstants.E_FAIL;

    /// <inheritdoc/>
    public int UpdateViewFrameCaption() => VSConstants.S_OK;

    /// <inheritdoc/>
    public int GetData(ref Guid riidKey, out object? pvtData)
    {
        if (riidKey == DefGuidList.guidIWpfTextViewHost && Shown.Properties.TryGetProperty<object>(typeof(IWpfTextViewHost), out var host))
        {
            pvtData = host;

            return VSConstants.S_OK;
        }

        return _values.TryGetValue(riidKey, out pvtData) ? VSConstants.S_OK : VSConstants.E_FAIL;
    }

    /// <inheritdoc/>
    public int SetData(ref Guid riidKey, object? vtData)
    {
        _values[riidKey] = vtData;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, nint pvaIn, nint pvaOut) => Chain.Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut);

    /// <inheritdoc/>
    public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, nint pCmdText) => Chain.QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText);

    private static InvalidOperationException NotOpen() => new("The editor has to be initialized first.");

    private static bool IsPartOfWord(char character) => char.IsLetterOrDigit(character) || character == '_';

    private static Place PlaceOf(SnapshotPoint point)
    {
        var line = point.GetContainingLine();

        return new Place(line.LineNumber, point - line.Start);
    }

    private static TextSpan SpanOf(SnapshotSpan span)
    {
        var start = PlaceOf(span.Start);
        var end = PlaceOf(span.End);

        return new TextSpan { iStartLine = start.Line, iStartIndex = start.Index, iEndLine = end.Line, iEndIndex = end.Index };
    }

    private SnapshotPoint? Find(int line, int index)
    {
        var text = Shown.TextSnapshot;
        if (line < 0 || line >= text.LineCount || index < 0)
        {
            return null;
        }

        var found = text.GetLineFromLineNumber(line);

        return found.Start + Math.Min(index, found.Length);
    }

    private int Show(TextSpan span, EnsureSpanVisibleOptions options)
    {
        if (Find(span.iStartLine, span.iStartIndex) is not { } start || Find(span.iEndLine, span.iEndIndex) is not { } end || end < start)
        {
            return VSConstants.E_INVALIDARG;
        }

        Shown.ViewScroller.EnsureSpanVisible(new SnapshotSpan(start, end), options);

        return VSConstants.S_OK;
    }

    private sealed record Place(int Line, int Index);
}
