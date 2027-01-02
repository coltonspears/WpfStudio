using WpfStudio.LanguageServers.Sessions;

namespace WpfStudio.LanguageServers.Helpers;

/// <summary>
/// The word for which a server has offered entries.
/// </summary>
/// <param name="Known">The file as it was then.</param>
/// <param name="Start">Where the word began.</param>
/// <param name="Length">How long it was.</param>
internal sealed record AskedPlace(KnownText Known, int Start, int Length)
{
    /// <summary>
    /// Where the word ended.
    /// </summary>
    public int End => Start + Length;
}
