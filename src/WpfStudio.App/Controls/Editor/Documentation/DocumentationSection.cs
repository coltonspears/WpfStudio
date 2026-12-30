using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;

namespace WpfStudio.App.Controls.Editor.Documentation;

/// <summary>
/// One documentation comment while the editor hides them. It reaches from the end of the line before the comment to the end of the
/// comment's last line, so that hiding it takes whole lines away and the lines left keep their numbers.
/// </summary>
internal sealed class DocumentationSection
{
    private readonly FoldingSection _lines;
    private TextAnchor _declarationStart;
    private TextAnchor _declarationEnd;

    /// <summary>
    /// Follows <paramref name="lines"/>, the lines of the comment above <paramref name="declaration"/>.
    /// </summary>
    public DocumentationSection(FoldingSection lines, TextDocument document, DocumentLine declaration)
    {
        _lines = lines;
        Declaration = declaration;
        _declarationStart = AnchorAt(document, declaration.Offset + TextUtilities.GetLeadingWhitespace(document, declaration).Length + 1);
        _declarationEnd = AnchorAt(document, declaration.EndOffset - 1);
    }

    /// <summary>
    /// The line of what the comment is about, which carries its mark.
    /// </summary>
    public DocumentLine Declaration { get; private set; }

    /// <summary>
    /// The lines, as the folding manager that takes them out of the text knows them.
    /// </summary>
    public FoldingSection Lines => _lines;

    /// <summary>
    /// The end of the line before the comment.
    /// </summary>
    public int Start => _lines.StartOffset;

    /// <summary>
    /// The end of the comment's last line.
    /// </summary>
    public int End => _lines.EndOffset;

    /// <summary>
    /// The comment is out of the text.
    /// </summary>
    public bool IsHidden
    {
        get => _lines.IsFolded;
        set => _lines.IsFolded = value;
    }

    /// <summary>
    /// <paramref name="part"/> of the text holds the comment and the line of its declaration, so that they go together. A declaration
    /// deleted a moment ago, before the comments were looked for again, is held by nothing.
    /// </summary>
    public bool IsHeldWithDeclaration(ISegment part) =>
        !_declarationEnd.IsDeleted
            && part.Offset <= Start
            && part.EndOffset > _declarationEnd.Offset;

    /// <summary>
    /// Takes in where the comment ends and what it stands above now. One that has come to stand above something else, because its
    /// declaration was deleted or a line was put between, is shown: out of sight it would describe the wrong code.
    /// </summary>
    public void Update(TextDocument document, int end, DocumentLine declaration)
    {
        if (_lines.EndOffset != end)
        {
            _lines.EndOffset = end;
        }

        if (!IsStillAbove(declaration))
        {
            IsHidden = false;
        }

        if (_declarationStart.IsDeleted || _declarationEnd.IsDeleted || !IsStillAbove(declaration))
        {
            _declarationStart = AnchorAt(document, declaration.Offset + TextUtilities.GetLeadingWhitespace(document, declaration).Length + 1);
            _declarationEnd = AnchorAt(document, declaration.EndOffset - 1);
        }

        Declaration = declaration;
    }

    private bool IsStillAbove(DocumentLine declaration) =>
        IsOn(_declarationStart, declaration) || IsOn(_declarationEnd, declaration);

    private static bool IsOn(TextAnchor anchor, DocumentLine line) => !anchor.IsDeleted && anchor.Line == line.LineNumber;

    // An anchor inside the text goes with it when all of the line is deleted, and outlives a change to one of its words.
    private static TextAnchor AnchorAt(TextDocument document, int offset)
    {
        var anchor = document.CreateAnchor(Math.Clamp(offset, 0, document.TextLength));
        anchor.SurviveDeletion = false;

        return anchor;
    }
}
