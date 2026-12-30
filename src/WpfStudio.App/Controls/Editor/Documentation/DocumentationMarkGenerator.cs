using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace WpfStudio.App.Controls.Editor.Documentation;

/// <summary>
/// Puts a small <c>///</c> after each declaration whose comment can be hidden. Pointing at it shows the comment, and a click opens the
/// comment in the text or hides it again.
/// </summary>
internal sealed class DocumentationMarkGenerator(EditorSurface owner, EditorDocumentation documentation) : VisualLineElementGenerator
{
    private const int PreviewDelay = 250;
    private const int PreviewDuration = 60_000;

    private DocumentationSection? _section;

    /// <inheritdoc/>
    public override void StartGeneration(ITextRunConstructionContext context)
    {
        base.StartGeneration(context);
        _section = documentation.AboveLine(context.VisualLine.FirstDocumentLine);
    }

    // The line's last document line grows as folded blocks are put in it, so the mark comes after a body folded behind its declaration.
    /// <inheritdoc/>
    public override int GetFirstInterestedOffset(int startOffset) =>
        _section is null
            ? -1
            : CurrentContext.VisualLine.LastDocumentLine.EndOffset;

    /// <inheritdoc/>
    public override VisualLineElement? ConstructElement(int offset)
    {
        if (_section is not { } section || offset != CurrentContext.VisualLine.LastDocumentLine.EndOffset)
        {
            return null;
        }

        _section = null;

        return new Mark(CreateMark(section));
    }

    private Border CreateMark(DocumentationSection section)
    {
        var size = Math.Max(8, owner.FontSize - 2);
        var padding = new Thickness(4, 0, 4, 0);

        var slashes = new TextBlock
        {
            Text = "///",
            FontFamily = owner.FontFamily,
            FontSize = size,
        };

        slashes.SetResourceReference(TextBlock.ForegroundProperty, section.IsHidden ? "SyntaxComment" : "AccentBrush");

        var mark = new Border
        {
            Margin = new Thickness(8, 0, 2, 0),
            Padding = padding,
            Background = System.Windows.Media.Brushes.Transparent,
            Child = slashes,
            CornerRadius = new CornerRadius(3),
            Cursor = Cursors.Hand,
            Tag = EditorAdornment.Tag,
            ToolTip = "",
        };

        AutomationProperties.SetName(mark, section.IsHidden ? "Show the documentation comment" : "Hide the documentation comment");
        TextBlock.SetBaselineOffset(mark, size * owner.FontFamily.Baseline);
        ToolTipService.SetInitialShowDelay(mark, PreviewDelay);
        ToolTipService.SetShowDuration(mark, PreviewDuration);

        mark.MouseEnter += (_, _) => mark.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        mark.MouseLeave += (_, _) => mark.Background = System.Windows.Media.Brushes.Transparent;
        // A mark is made each time its line is drawn, so its preview is made only once someone asks for it.
        mark.ToolTipOpening += (_, _) => mark.ToolTip = CreatePreview(section);

        mark.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            documentation.Toggle(section);
        };

        return mark;
    }

    private object CreatePreview(DocumentationSection section) =>
        section.IsHidden
            ? DocumentationPreview.Create(owner.Document.GetText(section.Start, section.End - section.Start).Trim(), "Click to open it here and edit it")
            : "Hide this comment";

    /// <summary>
    /// The mark in the text. It is no part of the line, whose end stays in front of it.
    /// </summary>
    private sealed class Mark(UIElement element) : BaselineElement(0, element)
    {
        public override bool HandlesLineBorders => true;

        public override int GetNextCaretPosition(int visualColumn, System.Windows.Documents.LogicalDirection direction, CaretPositioningMode mode) => -1;
    }
}
