using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// An entry of the list that an extension adds.
/// </summary>
/// <param name="editor">The editor.</param>
/// <param name="item">What the extension offers.</param>
/// <param name="accept">Puts it into the text: what it replaces, and the character that took it, or null for Tab, Enter and a click.</param>
/// <param name="report">Takes what goes wrong when the extension describes it.</param>
internal sealed class OfferedRow(TextEditor editor, ICompletionItem item, Action<ISegment, string?> accept, Action<Exception>? report)
    : CompletionRow(editor, item.Text, item.Note, TagsOf(item.Kind))
{
    private readonly Lazy<OfferedDetails> _details = new(() => Describe(item, editor, report));

    /// <summary>
    /// What the extension offers.
    /// </summary>
    public ICompletionItem Item => item;

    /// <inheritdoc/>
    public override string Text => item.FilterText;

    /// <inheritdoc/>
    public override string KindGlyph => item.Icon switch
    {
        { Glyph.Length: > 0 } icon       => icon.Glyph,
        not null when Image is not null  => "",
        _                                => base.KindGlyph
    };

    /// <inheritdoc/>
    public override ImageSource? Image => item.Icon is { Glyph.Length: 0 } icon ? ContributedIconImage.Of(icon) : null;

    /// <inheritdoc/>
    public override double Priority => item.IsPreferred ? 1 : 0;

    /// <inheritdoc/>
    public override object? Details => _details.Value;

    /// <inheritdoc/>
    public override void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        string? typed = null;
        if (insertionRequestEventArgs is TextCompositionEventArgs input)
        {
            typed = input.Text;
            input.Handled = true;
        }

        accept(completionSegment, typed);
    }

    private static OfferedDetails Describe(ICompletionItem item, TextEditor editor, Action<Exception>? report)
    {
        var details = new OfferedDetails(item, editor);
        details.DescribeAsync().Forget(report);

        return details;
    }

    // Roslyn's names for the kinds are the ones that colours and icons go by.
    private static IReadOnlyList<string> TagsOf(string? kind) => kind switch
    {
        null     => [],
        "struct" => ["Structure"],
        _        => [CultureInfo.InvariantCulture.TextInfo.ToTitleCase(kind).Replace(" ", "", StringComparison.Ordinal)]
    };
}
