using WpfStudio.Core.Markdown;

namespace WpfStudio.App.Features.Extensions.Pictures;

/// <summary>
/// Finds the pictures in a readme.
/// </summary>
public static class ReadmePictures
{
    private const string GitHub = "github.com";
    private const string GitHubFiles = ".githubusercontent.com";

    /// <summary>
    /// The addresses of the pictures, in their order. Only those beside the readme and on GitHub count: a picture from
    /// elsewhere is most often a badge, and fetching it would tell one more site who looks at the extension.
    /// </summary>
    /// <param name="text">The readme in Markdown.</param>
    /// <param name="readme">Where it is, which its addresses are relative to.</param>
    public static IReadOnlyList<Uri> Of(string text, Uri readme) =>
    [
        .. MarkdownDocument.Parse(text).Blocks
            .SelectMany(ImagesOf)
            .Select(image => AddressOf(image, readme))
            .OfType<Uri>()
            .Distinct()
    ];

    private static IEnumerable<MarkdownImage> ImagesOf(MarkdownBlock block) => block switch
    {
        MarkdownHeading heading     => ImagesIn(heading.Content),
        MarkdownParagraph paragraph => ImagesIn(paragraph.Content),
        MarkdownQuote quote         => quote.Children.SelectMany(ImagesOf),
        MarkdownList list           => list.Items.SelectMany(item => item.Children).SelectMany(ImagesOf),
        MarkdownTable table         => table.Rows.SelectMany(row => row).SelectMany(ImagesIn),
        _                           => []
    };

    private static IEnumerable<MarkdownImage> ImagesIn(IReadOnlyList<MarkdownInline> content) => content.SelectMany(part => part switch
    {
        MarkdownImage image       => [image],
        MarkdownLink link         => ImagesIn(link.Content),
        MarkdownEmphasis emphasis => ImagesIn(emphasis.Content),
        _                         => []
    });

    private static Uri? AddressOf(MarkdownImage image, Uri readme)
    {
        if (!Uri.TryCreate(readme, image.Source, out var address) || address.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var isKnown = address.Host == readme.Host || address.Host == GitHub || address.Host.EndsWith(GitHubFiles, StringComparison.Ordinal);
        if (!isKnown || address.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // GitHub answers with a page around the picture when the address is the one people copy from their browser.
        return address.Host == GitHub
            ? new Uri(address.AbsoluteUri.Replace("/blob/", "/raw/", StringComparison.Ordinal))
            : address;
    }
}
