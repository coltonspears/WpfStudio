using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// The selection of an open file in the automation model. Its members are those of <see cref="TextSelection"/> that work.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="document">The text.</param>
internal sealed class TextSelectionAutomation(IAutomation automation, TextDocumentAutomation document) : AutomationObject(automation)
{
    public TextDocument Parent => document.Interface;

    public VirtualPoint ActivePoint => document.PointAt(Active);

    public VirtualPoint AnchorPoint => document.PointAt(Anchor);

    public VirtualPoint TopPoint => document.PointAt(Start);

    public VirtualPoint BottomPoint => document.PointAt(End);

    public int AnchorColumn => AnchorPoint.DisplayColumn;

    public int CurrentColumn => ActivePoint.DisplayColumn;

    public int CurrentLine => Lines.LineOf(Active);

    public int TopLine => Lines.LineOf(Start);

    public int BottomLine => Lines.LineOf(End);

    public bool IsEmpty => document.Document.SelectionLength == 0;

    public bool IsActiveEndGreater => Active >= Anchor;

    private int ColumnInLine => Active - Lines.StartOf(CurrentLine) + 1;

    public vsSelectionMode Mode => vsSelectionMode.vsSelectionModeStream;

    public string Text
    {
        get => Lines.Text[Start..End];
        set => Insert(value, (int)vsInsertFlags.vsInsertFlagsCollapseToEnd);
    }

    private LineMap Lines => document.Lines;

    private int Start => document.Document.SelectionStart;

    private int End => Start + document.Document.SelectionLength;

    private int Active => document.Document.Caret;

    // The caret is at one end of the selection, so the anchor is at the other.
    private int Anchor => Active == Start ? End : Start;

    public void Insert(string Text, int vsInsertFlagsCollapseToEndValue = (int)vsInsertFlags.vsInsertFlagsCollapseToEnd)
    {
        var flags = (vsInsertFlags)vsInsertFlagsCollapseToEndValue;
        var (start, length) = (Start, End - Start);
        (start, length) = flags.HasFlag(vsInsertFlags.vsInsertFlagsInsertAtEnd) ? (End, 0) : flags.HasFlag(vsInsertFlags.vsInsertFlagsInsertAtStart) ? (Start, 0) : (start, length);
        document.Replace(start, length, Text);
        if (flags.HasFlag(vsInsertFlags.vsInsertFlagsContainNewText))
        {
            document.Document.Select(start, Text.Length);

            return;
        }

        document.Document.Select(flags.HasFlag(vsInsertFlags.vsInsertFlagsCollapseToStart) ? start : start + Text.Length, 0);
    }

    public void NewLine(int Count = 1) => Insert(string.Concat(Enumerable.Repeat(Lines.Text.Contains("\r\n", StringComparison.Ordinal) || Lines.Count == 1 ? "\r\n" : "\n", Count)));

    public void Delete(int Count = 1) => Remove(Count);

    public void DeleteLeft(int Count = 1) => Remove(-Count);

    public void Backspace(int Count = 1) => Remove(-Count);

    public void Collapse() => document.Document.Select(Active, 0);

    public void Cancel() => Collapse();

    public void SelectAll() => document.Document.Select(0, Lines.Text.Length);

    public void SelectLine()
    {
        var line = CurrentLine;
        var start = Lines.StartOf(line);
        document.Document.Select(start, (line < Lines.Count ? Lines.StartOf(line + 1) : Lines.Text.Length) - start);
    }

    public void SwapAnchor()
    {
        // The editor puts the caret at the end of a selection that is made for it.
    }

    public void CharLeft(bool Extend = false, int Count = 1) => Move(Lines.FromAbsolute(Lines.AbsoluteOf(Active) - Count), Extend);

    public void CharRight(bool Extend = false, int Count = 1) => Move(Lines.FromAbsolute(Lines.AbsoluteOf(Active) + Count), Extend);

    public void WordLeft(bool Extend = false, int Count = 1) => Move(Words.Left(Lines.Text, Active, Count), Extend);

    public void WordRight(bool Extend = false, int Count = 1) => Move(Words.Right(Lines.Text, Active, Count), Extend);

    public void LineUp(bool Extend = false, int Count = 1) => Move(Lines.OffsetOf(CurrentLine - Count, ColumnInLine), Extend);

    public void LineDown(bool Extend = false, int Count = 1) => Move(Lines.OffsetOf(CurrentLine + Count, ColumnInLine), Extend);

    public void StartOfDocument(bool Extend = false) => Move(0, Extend);

    public void EndOfDocument(bool Extend = false) => Move(Lines.Text.Length, Extend);

    public void EndOfLine(bool Extend = false) => Move(Lines.EndOf(CurrentLine), Extend);

    public void StartOfLine(vsStartOfLineOptions Where = vsStartOfLineOptions.vsStartOfLineOptionsFirstColumn, bool Extend = false)
    {
        var start = Lines.StartOf(CurrentLine);
        if (Where == vsStartOfLineOptions.vsStartOfLineOptionsFirstText)
        {
            while (start < Lines.EndOf(CurrentLine) && char.IsWhiteSpace(Lines.Text[start]))
            {
                start++;
            }
        }

        Move(start, Extend);
    }

    public void GotoLine(int Line, bool Select = false)
    {
        Move(Lines.StartOf(Line), isExtended: false);
        if (Select)
        {
            SelectLine();
        }
    }

    public void MoveTo(int Line, int Column, bool Extend = false) => Move(Lines.OffsetOf(Line, Column), Extend);

    public void MoveToLineAndOffset(int Line, int Offset, bool Extend = false) => Move(Lines.OffsetOf(Line, Offset), Extend);

    public void MoveToAbsoluteOffset(int Offset, bool Extend = false) => Move(Lines.FromAbsolute(Offset), Extend);

    public void MoveToPoint(TextPoint Point, bool Extend = false) => Move(document.OffsetOf(Point), Extend);

    public bool FindText(string Pattern, int vsFindOptionsValue = 0)
    {
        if (TextSearch.Find(Lines.Text, Pattern, End, vsFindOptionsValue) is not { } found)
        {
            return false;
        }

        document.Document.Select(found.Start, found.Length);

        return true;
    }

    public void Indent(int Count = 1) => Indentation.Change(document, Start, End, Count);

    public void Unindent(int Count = 1) => Indentation.Change(document, Start, End, -Count);

    public void SmartFormat() => Automation.Commands.RunByName("Edit.FormatSelection", argument: null);

    public void Copy() => Automation.Commands.RunByName("Edit.Copy", argument: null);

    public void Cut() => Automation.Commands.RunByName("Edit.Cut", argument: null);

    public void Paste() => Automation.Commands.RunByName("Edit.Paste", argument: null);

    private void Move(int to, bool isExtended)
    {
        if (!isExtended)
        {
            document.Document.Select(to, 0);

            return;
        }

        var anchor = Anchor;
        document.Document.Select(Math.Min(anchor, to), Math.Abs(to - anchor));
    }

    private void Remove(int count)
    {
        var (start, end) = (Start, End);
        if (start == end)
        {
            var other = Lines.FromAbsolute(Lines.AbsoluteOf(Active) + count);
            (start, end) = (Math.Min(Active, other), Math.Max(Active, other));
        }

        document.Replace(start, end - start, "");
        document.Document.Select(start, 0);
    }
}
