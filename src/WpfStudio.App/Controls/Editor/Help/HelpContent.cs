using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit;
using WpfStudio.Extensibility.Languages;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// Draws what an extension says about code, in the look of the editor's own cards.
/// </summary>
internal static class HelpContent
{
    private const double SmallestText = 11;

    /// <summary>
    /// The element for a text, a <see cref="MarkdownText"/> or an element of the extension's own.
    /// </summary>
    /// <param name="content">What the extension says.</param>
    /// <param name="editor">The editor, whose font the card uses.</param>
    public static UIElement ElementOf(object content, TextEditor editor) => content switch
    {
        UIElement element     => element,
        MarkdownText markdown => MarkdownBlocks.Draw(markdown.Source, editor),
        _                     => TextOf(content.ToString() ?? "", editor)
    };

    /// <summary>
    /// The size of the text in a card.
    /// </summary>
    /// <param name="editor">The editor.</param>
    public static double TextSizeOf(TextEditor editor) => Math.Max(SmallestText, editor.FontSize - 0.5);

    private static TextBlock TextOf(string text, TextEditor editor) =>
        new TextBlock
        {
            Text = text,
            FontSize = TextSizeOf(editor),
            TextWrapping = TextWrapping.Wrap
        }.WithResource(TextBlock.ForegroundProperty, "TextBrush");
}
