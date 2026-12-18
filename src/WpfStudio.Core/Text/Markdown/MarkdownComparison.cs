namespace WpfStudio.Core.Text.Markdown;

/// <summary>
/// Whether two parsed blocks show the same, so a preview can keep what it rendered for one in place of the other. Equal
/// source text is not enough: a reference link's address comes from a definition elsewhere in the file. Line numbers are
/// ignored, since a block that only moved shows the same.
/// </summary>
public static class MarkdownComparison
{
    public static bool RendersSame(MarkdownBlock? a, MarkdownBlock? b) => (a, b) switch
    {
        (null, null) => true,
        (MarkdownHeading x, MarkdownHeading y) => x.Level == y.Level && x.Anchor == y.Anchor && Same(x.Content, y.Content),
        (MarkdownParagraph x, MarkdownParagraph y) => Same(x.Content, y.Content),
        (MarkdownCodeBlock x, MarkdownCodeBlock y) => x.Language == y.Language && x.Code == y.Code,
        (MarkdownHtmlBlock x, MarkdownHtmlBlock y) => x.Text == y.Text,
        (MarkdownQuote x, MarkdownQuote y) => Same(x.Blocks, y.Blocks),
        (MarkdownList x, MarkdownList y) => x.IsOrdered == y.IsOrdered && x.Start == y.Start && x.Items.Count == y.Items.Count
            && x.Items.Zip(y.Items).All(pair => pair.First.IsChecked == pair.Second.IsChecked && Same(pair.First.Blocks, pair.Second.Blocks)),
        (MarkdownRule, MarkdownRule) => true,
        (MarkdownTable x, MarkdownTable y) => x.Alignments.SequenceEqual(y.Alignments) && Same(x.Header, y.Header)
            && x.Rows.Count == y.Rows.Count && x.Rows.Zip(y.Rows).All(pair => Same(pair.First, pair.Second)),
        _ => false,
    };

    private static bool Same(IReadOnlyList<MarkdownBlock> a, IReadOnlyList<MarkdownBlock> b) =>
        a.Count == b.Count && a.Zip(b).All(pair => RendersSame(pair.First, pair.Second));

    private static bool Same(IReadOnlyList<IReadOnlyList<MarkdownInline>> a, IReadOnlyList<IReadOnlyList<MarkdownInline>> b) =>
        a.Count == b.Count && a.Zip(b).All(pair => Same(pair.First, pair.Second));

    private static bool Same(IReadOnlyList<MarkdownInline> a, IReadOnlyList<MarkdownInline> b) =>
        a.Count == b.Count && a.Zip(b).All(pair => Same(pair.First, pair.Second));

    private static bool Same(MarkdownInline a, MarkdownInline b) => (a, b) switch
    {
        (MarkdownSpan x, MarkdownSpan y) => x.Kind == y.Kind && Same(x.Content, y.Content),
        (MarkdownLink x, MarkdownLink y) => x.Url == y.Url && x.Title == y.Title && Same(x.Content, y.Content),
        // Text, code, images and line breaks hold only strings, which records compare by value.
        _ => a.Equals(b),
    };
}
