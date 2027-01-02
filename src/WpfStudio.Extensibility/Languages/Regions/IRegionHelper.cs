namespace WpfStudio.Extensibility.Languages.Regions;

/// <summary>
/// Knows which parts of a text can be folded.
/// </summary>
public interface IRegionHelper
{
    /// <summary>
    /// The parts as far as they are known now. A <see cref="RegionsChangedMessage"/> follows when they change.
    /// </summary>
    /// <param name="path">The file.</param>
    IReadOnlyList<CodeRegion> Find(string path);
}
