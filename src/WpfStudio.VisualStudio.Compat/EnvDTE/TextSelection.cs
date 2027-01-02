namespace EnvDTE;

/// <summary>
/// The selected text of a document.
/// </summary>
public interface TextSelection
{
    DTE DTE { get; }

    TextDocument Parent { get; }

    VirtualPoint AnchorPoint { get; }

    VirtualPoint ActivePoint { get; }

    int AnchorColumn { get; }

    int BottomLine { get; }

    VirtualPoint BottomPoint { get; }

    int CurrentColumn { get; }

    int CurrentLine { get; }

    bool IsEmpty { get; }

    bool IsActiveEndGreater { get; }

    string Text { get; set; }

    int TopLine { get; }

    VirtualPoint TopPoint { get; }

    vsSelectionMode Mode { get; set; }

    void Backspace(int Count = 1);

    void Cancel();

    void CharLeft(bool Extend = false, int Count = 1);

    void CharRight(bool Extend = false, int Count = 1);

    void Collapse();

    void Copy();

    void Cut();

    void Delete(int Count = 1);

    void DeleteLeft(int Count = 1);

    void EndOfDocument(bool Extend = false);

    void EndOfLine(bool Extend = false);

    bool FindText(string Pattern, int vsFindOptionsValue = 0);

    void GotoLine(int Line, bool Select = false);

    void Indent(int Count = 1);

    void Insert(string Text, int vsInsertFlagsCollapseToEndValue = 1);

    void LineDown(bool Extend = false, int Count = 1);

    void LineUp(bool Extend = false, int Count = 1);

    void MoveTo(int Line, int Column, bool Extend = false);

    void MoveToAbsoluteOffset(int Offset, bool Extend = false);

    void MoveToLineAndOffset(int Line, int Offset, bool Extend = false);

    void MoveToPoint(TextPoint Point, bool Extend = false);

    void NewLine(int Count = 1);

    void Paste();

    void SelectAll();

    void SelectLine();

    void SmartFormat();

    void StartOfDocument(bool Extend = false);

    void StartOfLine(vsStartOfLineOptions Where = vsStartOfLineOptions.vsStartOfLineOptionsFirstColumn, bool Extend = false);

    void SwapAnchor();

    void Unindent(int Count = 1);

    void WordLeft(bool Extend = false, int Count = 1);

    void WordRight(bool Extend = false, int Count = 1);
}
