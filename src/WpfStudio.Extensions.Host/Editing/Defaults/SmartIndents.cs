using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// Says how far a new line is indented: what the extension for the kind of text says, or as far as the line before.
/// </summary>
[Export(typeof(ISmartIndentationService))]
[Export]
internal sealed class SmartIndents : ISmartIndentationService
{
    /// <summary>
    /// The extensions that know better.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<ISmartIndentProvider, PartInfo>> Providers { get; init; }

    /// <summary>
    /// Keeps failures of extensions with them.
    /// </summary>
    [Import]
    public required IGuardedOperations Guard { get; init; }

    /// <summary>
    /// Whether an extension indents the lines of an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    public bool IsExtended(ITextView view) => IndentOf(view) is not null;

    /// <summary>
    /// Asks the extension alone.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="line">The line.</param>
    /// <returns>The number of columns, or null when no extension has an opinion.</returns>
    public int? Ask(ITextView view, ITextSnapshotLine line) =>
        IndentOf(view) is { } indent ? Guard.CallExtensionPoint(indent, () => indent.GetDesiredIndentation(line), null) : null;

    /// <inheritdoc/>
    public int? GetDesiredIndentation(ITextView textView, ITextSnapshotLine line)
    {
        if (Ask(textView, line) is { } desired)
        {
            return desired;
        }

        for (var number = line.LineNumber - 1; number >= 0; number--)
        {
            var text = line.Snapshot.GetLineFromLineNumber(number).GetText();
            var length = text.TakeWhile(char.IsWhiteSpace).Count();
            if (length < text.Length)
            {
                var tab = textView.Options.GetOptionValue(DefaultOptions.TabSizeOptionId);

                return text[..length].Aggregate(0, (column, character) => character == '\t' ? column + tab - (column % tab) : column + 1);
            }
        }

        return 0;
    }

    private ISmartIndent? IndentOf(ITextView view) => view.Properties.GetOrCreateSingletonProperty(
        typeof(ISmartIndent),
        () => view is EditorView editor
            ? Providers.Where(provider => provider.Metadata.Fits(editor))
                .Select(provider => Guard.InstantiateExtension(this, provider, maker => maker?.CreateSmartIndent(view)))
                .FirstOrDefault(indent => indent is not null)
            : null);
}
