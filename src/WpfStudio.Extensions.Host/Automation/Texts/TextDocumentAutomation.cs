using EnvDTE;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Documents;

namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// The text of an open file in the automation model. Its members are those of <see cref="TextDocument"/> that work.
/// </summary>
internal sealed class TextDocumentAutomation : AutomationObject
{
    private readonly RunningDocument _running;
    private readonly List<WeakReference<TextPointAutomation>> _points = [];
    private LineMap _lines = new("");

    /// <summary>
    /// Creates the object.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="running">The open file.</param>
    public TextDocumentAutomation(IAutomation automation, RunningDocument running)
        : base(automation)
    {
        _running = running;
        Interface = PartialObject.Of<TextDocument>(this);
        Selection = PartialObject.Of<TextSelection>(new TextSelectionAutomation(automation, this));
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public TextDocument Interface { get; }

    public Document Parent => Automation.Of(_running);

    public TextSelection Selection { get; }

    public TextPoint StartPoint => PointAt(0);

    public TextPoint EndPoint => PointAt(Document.Text.Length);

    public string Language => Document.Language;

    public string Type => "Text";

    public int TabSize => Document.TabSize;

    public int IndentSize => Document.TabSize;

    /// <summary>
    /// The document.
    /// </summary>
    internal IIdeDocument Document => _running.Document;

    /// <summary>
    /// The lines of the text as it is now.
    /// </summary>
    internal LineMap Lines
    {
        get
        {
            var text = Document.Text;
            if (!ReferenceEquals(text, _lines.Text))
            {
                _lines = new LineMap(text);
            }

            return _lines;
        }
    }

    public EditPoint CreateEditPoint(TextPoint? TextPoint = null) => PointAt(TextPoint is null ? 0 : OffsetOf(TextPoint));

    public void ClearBookmarks()
    {
        // WpfStudio keeps its bookmarks apart from the text, and they are the user's own.
    }

    public bool ReplaceText(string FindText, string ReplaceText, int Flags = 0)
    {
        // The flag for a search that tells capital letters apart.
        const int matchCase = 4;
        var comparison = (Flags & matchCase) != 0 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var text = Document.Text;
        var edits = new List<DocumentEdit>();
        for (var at = text.IndexOf(FindText, comparison); at >= 0; at = text.IndexOf(FindText, at + FindText.Length, comparison))
        {
            edits.Add(new DocumentEdit(at, FindText.Length, ReplaceText));
        }

        Document.Edit(edits);

        return edits.Count > 0;
    }

    /// <summary>
    /// A new point at a place.
    /// </summary>
    /// <param name="offset">The place in the text, from 0.</param>
    /// <returns>The point.</returns>
    internal ITextPointObjects PointAt(int offset)
    {
        var point = new TextPointAutomation(Automation, this, offset);
        _points.RemoveAll(known => !known.TryGetTarget(out _));
        _points.Add(new WeakReference<TextPointAutomation>(point));

        return point.Interface;
    }

    /// <summary>
    /// The place of a point that an extension passes.
    /// </summary>
    /// <param name="point">The point.</param>
    /// <returns>The place in the text, from 0.</returns>
    internal int OffsetOf(TextPoint point) => point is IPartialObject { Target: TextPointAutomation own } ? own.Offset : Lines.OffsetOf(point.Line, point.LineCharOffset);

    /// <summary>
    /// The place that an extension means with a point or with a number of characters.
    /// </summary>
    /// <param name="from">The place to count from.</param>
    /// <param name="pointOrCount">The point or the number.</param>
    /// <returns>The place in the text, from 0.</returns>
    internal int OffsetOf(int from, object pointOrCount) => pointOrCount is TextPoint point
        ? OffsetOf(point)
        : Lines.FromAbsolute(Lines.AbsoluteOf(from) + Convert.ToInt32(pointOrCount, System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>
    /// Changes the text. Points behind the change move with it.
    /// </summary>
    /// <param name="start">Where the change begins.</param>
    /// <param name="length">How much text goes.</param>
    /// <param name="text">What comes in its place.</param>
    internal void Replace(int start, int length, string text)
    {
        Document.Edit([new DocumentEdit(start, length, text)]);
        foreach (var known in _points)
        {
            if (known.TryGetTarget(out var point))
            {
                point.Follow(start, length, text.Length);
            }
        }
    }
}
