using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls.Editor.Documentation;

/// <summary>
/// The documentation comments of the file an editor shows, kept in step with its text.
/// </summary>
internal sealed class DocumentationSections(EditorSurface owner)
{
    private const int MaximumCharacters = 2_000_000;

    private readonly TextDocument _document = owner.Document;
    private Dictionary<DocumentLine, DocumentationSection> _byDeclaration = [];

    /// <summary>
    /// The lines of the comments, which this takes out of the text while they are folded.
    /// </summary>
    public FoldingManager Lines { get; } = new(owner.Document);

    /// <summary>
    /// Every comment that can be hidden, in the order of the text.
    /// </summary>
    public IReadOnlyCollection<DocumentationSection> All => _byDeclaration.Values;

    /// <summary>
    /// The comment above the declaration on <paramref name="line"/>, if it can be hidden.
    /// </summary>
    public DocumentationSection? AboveLine(DocumentLine line) => _byDeclaration.GetValueOrDefault(line);

    /// <summary>
    /// The hidden comment that <paramref name="offset"/> is in, its end included.
    /// </summary>
    public DocumentationSection? HiddenAt(int offset) =>
        All.FirstOrDefault(section => section.IsHidden && offset > section.Start && offset <= section.End);

    /// <summary>
    /// The hidden comments that <paramref name="selection"/> reaches into without holding the whole line of their declaration as well.
    /// </summary>
    public IReadOnlyList<DocumentationSection> HiddenIn(Selection selection) =>
    [
        .. All
            .Where(section => section.IsHidden)
            .Where(section => selection.Segments.Any(part => part.StartOffset < section.End && part.EndOffset > section.Start))
            .Where(section => !selection.Segments.Any(section.IsHeldWithDeclaration)),
    ];

    /// <summary>
    /// Takes the lines of <paramref name="section"/> out of the text.
    /// </summary>
    public void Hide(DocumentationSection section)
    {
        section.IsHidden = true;
        Redraw([section.Declaration]);
    }

    /// <summary>
    /// Puts the lines of <paramref name="section"/> back in the text.
    /// </summary>
    public void Show(DocumentationSection section)
    {
        section.IsHidden = false;
        Redraw([section.Declaration]);
    }

    /// <summary>
    /// Finds the comments as the text has them now. Those already known stay hidden or open, and new ones are hidden.
    /// </summary>
    public void Update()
    {
        var known = Lines.AllFoldings.ToHashSet();
        var before = _byDeclaration;

        var kept = before
            .Values
            .Where(section => known.Contains(section.Lines))
            .DistinctBy(section => section.Start)
            .ToDictionary(section => section.Start);

        _byDeclaration = [];

        foreach (var found in Find())
        {
            if (kept.Remove(found.Start, out var section))
            {
                section.Update(_document, found.End, found.Declaration);
            }
            else
            {
                section = Add(found);
            }

            _byDeclaration[found.Declaration] = section;
        }

        foreach (var gone in known.Except(All.Select(section => section.Lines)))
        {
            Lines.RemoveFolding(gone);
        }

        Redraw(before.Keys.Except(_byDeclaration.Keys).Concat(_byDeclaration.Keys.Except(before.Keys)));
    }

    private IEnumerable<FoundComment> Find()
    {
        if (_document.TextLength > MaximumCharacters)
        {
            yield break;
        }

        var text = owner.Text;

        foreach (var comment in CSharpFoldingCache.FindDocumentation(text))
        {
            // The first line of a file has no line before it to hide behind.
            if (_document.GetLineByOffset(comment.Start).PreviousLine is { } previous
                && DocumentationComments.DeclarationOf(text, comment) is { } declaration)
            {
                yield return new FoundComment(previous.EndOffset, comment.End, _document.GetLineByOffset(declaration));
            }
        }
    }

    // A comment that is being written is found with the caret in it, and stays.
    private DocumentationSection Add(FoundComment found)
    {
        var lines = Lines.CreateFolding(found.Start, found.End);
        var isBeingWritten = owner.CaretOffset > found.Start && owner.CaretOffset <= found.End;
        lines.IsFolded = !isBeingWritten;

        return new DocumentationSection(lines, _document, found.Declaration);
    }

    private void Redraw(IEnumerable<DocumentLine> lines)
    {
        foreach (var line in lines.Where(line => !line.IsDeleted))
        {
            owner.TextArea.TextView.Redraw(line);
        }
    }

    /// <summary>
    /// A comment as the text has it now, with the end of the line before it as its start.
    /// </summary>
    private sealed record FoundComment(int Start, int End, DocumentLine Declaration);
}
