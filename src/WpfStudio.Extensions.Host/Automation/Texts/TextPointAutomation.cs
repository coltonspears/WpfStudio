using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// A place in a text, from which an extension reads and writes. Its members are those of <see cref="ITextPointObjects"/> that work.
/// </summary>
internal sealed class TextPointAutomation : AutomationObject
{
    private readonly TextDocumentAutomation _document;

    /// <summary>
    /// Creates a point.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="document">The text.</param>
    /// <param name="offset">The place, from 0.</param>
    public TextPointAutomation(IAutomation automation, TextDocumentAutomation document, int offset)
        : base(automation)
    {
        _document = document;
        Offset = offset;
        Interface = PartialObject.Of<ITextPointObjects>(this);
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public ITextPointObjects Interface { get; }

    public TextDocument Parent => _document.Interface;

    public int Line => Lines.LineOf(Offset);

    public int LineCharOffset => Offset - Lines.StartOf(Line) + 1;

    public int AbsoluteCharOffset => Lines.AbsoluteOf(Offset);

    public int DisplayColumn => ColumnOf(Offset);

    public int VirtualCharOffset => LineCharOffset;

    public int VirtualDisplayColumn => DisplayColumn;

    public int LineLength => Lines.EndOf(Line) - Lines.StartOf(Line);

    public bool AtStartOfDocument => Offset == 0;

    public bool AtEndOfDocument => Offset >= Lines.Text.Length;

    public bool AtStartOfLine => Offset == Lines.StartOf(Line);

    public bool AtEndOfLine => Offset >= Lines.EndOf(Line);

    /// <summary>
    /// The place in the text, from 0.
    /// </summary>
    internal int Offset { get => Math.Min(field, _document.Document.Text.Length); private set; }

    private LineMap Lines => _document.Lines;

    public bool EqualTo(TextPoint Point) => Offset == _document.OffsetOf(Point);

    public bool LessThan(TextPoint Point) => Offset < _document.OffsetOf(Point);

    public bool GreaterThan(TextPoint Point) => Offset > _document.OffsetOf(Point);

    public bool TryToShow(vsPaneShowHow How = vsPaneShowHow.vsPaneShowCentered, object? PointOrCount = null)
    {
        _document.Document.Select(Offset, 0);

        return true;
    }

    public EditPoint CreateEditPoint() => _document.PointAt(Offset);

    public void CharLeft(int Count = 1) => Offset = Moved(-Count);

    public void CharRight(int Count = 1) => Offset = Moved(Count);

    public void StartOfLine() => Offset = Lines.StartOf(Line);

    public void EndOfLine() => Offset = Lines.EndOf(Line);

    public void StartOfDocument() => Offset = 0;

    public void EndOfDocument() => Offset = Lines.Text.Length;

    public void WordLeft(int Count = 1) => Offset = Words.Left(Lines.Text, Offset, Count);

    public void WordRight(int Count = 1) => Offset = Words.Right(Lines.Text, Offset, Count);

    public void LineUp(int Count = 1) => Offset = Lines.OffsetOf(Line - Count, LineCharOffset);

    public void LineDown(int Count = 1) => Offset = Lines.OffsetOf(Line + Count, LineCharOffset);

    public void MoveToPoint(TextPoint Point) => Offset = _document.OffsetOf(Point);

    // The parameter bears the name of the property, as it does in Visual Studio.
    public void MoveToLineAndOffset(int Line, int Offset) => this.Offset = Lines.OffsetOf(Line, Offset);

    public void MoveToAbsoluteOffset(int Offset) => this.Offset = Lines.FromAbsolute(Offset);

    public string GetText(object PointOrCount)
    {
        var other = _document.OffsetOf(Offset, PointOrCount);

        return Lines.Text[Math.Min(Offset, other)..Math.Max(Offset, other)];
    }

    public string GetLines(int Start, int ExclusiveEnd) => ExclusiveEnd <= Start ? "" : Lines.Text[Lines.StartOf(Start)..Lines.EndOf(ExclusiveEnd - 1)];

    public void Insert(string Text)
    {
        var at = Offset;
        _document.Replace(at, 0, Text);
        Offset = at + Text.Length;
    }

    public void Delete(object PointOrCount) => ReplaceText(PointOrCount, "", 0);

    public void ReplaceText(object PointOrCount, string Text, int Flags)
    {
        var other = _document.OffsetOf(Offset, PointOrCount);
        var start = Math.Min(Offset, other);
        _document.Replace(start, Math.Abs(other - Offset), Text);
        Offset = start + Text.Length;
    }

    public bool FindPattern(string Pattern, int vsFindOptionsValue, ref EditPoint? EndPoint, ref TextRanges? Tags)
    {
        var found = TextSearch.Find(Lines.Text, Pattern, Offset, vsFindOptionsValue);
        if (found is null)
        {
            return false;
        }

        Offset = found.Start;
        EndPoint = _document.PointAt(found.Start + found.Length);

        return true;
    }

    public void Indent(TextPoint? Point = null, int Count = 1) => Indentation.Change(_document, Offset, Point is null ? Offset : _document.OffsetOf(Point), Count);

    public void Unindent(TextPoint? Point = null, int Count = 1) => Indentation.Change(_document, Offset, Point is null ? Offset : _document.OffsetOf(Point), -Count);

    /// <summary>
    /// Moves with the text when something before the point changes.
    /// </summary>
    /// <param name="start">Where the change begins.</param>
    /// <param name="removed">How much text went.</param>
    /// <param name="added">How much came.</param>
    internal void Follow(int start, int removed, int added)
    {
        if (Offset >= start + removed && Offset > start)
        {
            Offset += added - removed;
        }
        else if (Offset > start)
        {
            Offset = start;
        }
    }

    private int Moved(int count) => Lines.FromAbsolute(Lines.AbsoluteOf(Offset) + count);

    private int ColumnOf(int offset)
    {
        var column = 1;
        for (var at = Lines.StartOf(Line); at < offset; at++)
        {
            column += Lines.Text[at] == '\t' ? _document.TabSize - ((column - 1) % _document.TabSize) : 1;
        }

        return column;
    }
}
