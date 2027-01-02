using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// What a server has found in a text.
/// </summary>
/// <param name="Text">The text.</param>
/// <param name="Regions">The parts that can be folded.</param>
internal sealed record FoundRegions(SentText Text, IReadOnlyList<CodeRegion> Regions)
{
    /// <summary>
    /// The parts in the text as it is now, until the server has seen it.
    /// </summary>
    public IReadOnlyList<CodeRegion> Move()
    {
        var now = Text.Document.Text;
        if (now == Text.Lines.Text)
        {
            return Regions;
        }

        var change = TextChange.Between(Text.Lines.Text, now);

        return
        [
            .. Regions
                .Select(region => region with
                {
                    Start = Move(region.Start, change),
                    End = Move(region.End, change)
                })
                .Where(region => region.End > region.Start)
        ];
    }

    private static int Move(int offset, TextChange change)
    {
        if (offset <= change.Start)
        {
            return offset;
        }

        var grown = change.Text.Length - change.Length;

        return offset >= change.Start + change.Length ? offset + grown : change.Start;
    }
}
