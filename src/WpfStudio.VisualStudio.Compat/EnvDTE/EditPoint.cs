namespace EnvDTE;

/// <summary>
/// A place in text from which the text can be changed.
/// </summary>
public interface EditPoint : TextPoint
{
    new DTE DTE { get; }

    new TextDocument Parent { get; }

    new int Line { get; }

    new int LineCharOffset { get; }

    new int AbsoluteCharOffset { get; }

    new int DisplayColumn { get; }

    new bool AtEndOfDocument { get; }

    new bool AtStartOfDocument { get; }

    new bool AtEndOfLine { get; }

    new bool AtStartOfLine { get; }

    new int LineLength { get; }

    new bool EqualTo(TextPoint Point);

    new bool LessThan(TextPoint Point);

    new bool GreaterThan(TextPoint Point);

    new bool TryToShow(vsPaneShowHow How = vsPaneShowHow.vsPaneShowCentered, object PointOrCount = null);

    new EditPoint CreateEditPoint();

    void CharLeft(int Count = 1);

    void CharRight(int Count = 1);

    void EndOfLine();

    void StartOfLine();

    void EndOfDocument();

    void StartOfDocument();

    void WordLeft(int Count = 1);

    void WordRight(int Count = 1);

    void LineUp(int Count = 1);

    void LineDown(int Count = 1);

    void MoveToPoint(TextPoint Point);

    void MoveToLineAndOffset(int Line, int Offset);

    void MoveToAbsoluteOffset(int Offset);

    bool FindPattern(string Pattern, int vsFindOptionsValue, ref EditPoint EndPoint, ref TextRanges Tags);

    string GetText(object PointOrCount);

    string GetLines(int Start, int ExclusiveEnd);

    void Insert(string Text);

    void Delete(object PointOrCount);

    void ReplaceText(object PointOrCount, string Text, int Flags);

    void Copy(object PointOrCount, bool Append = false);

    void Cut(object PointOrCount, bool Append = false);

    void Paste();

    void Indent(TextPoint Point = null, int Count = 1);

    void Unindent(TextPoint Point = null, int Count = 1);

    void SmartFormat(TextPoint Point);
}
