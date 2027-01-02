using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensions.Host.Editing.Sessions;

namespace WpfStudio.Extensions.Host.Editing.Languages.Regions;

/// <summary>
/// Gives the foldable parts that extensions know to WpfStudio's folding.
/// </summary>
/// <param name="sessions">The editors that extensions have something to do with.</param>
internal sealed class RegionHelper(IOpenSessions sessions) : IRegionHelper
{
    /// <inheritdoc/>
    public IReadOnlyList<CodeRegion> Find(string path) =>
        sessions.Find(path)?.View.Properties.TryGetProperty(typeof(GuestRegions), out GuestRegions regions) == true ? regions.Find() : [];
}
