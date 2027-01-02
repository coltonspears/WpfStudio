using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Judges how well a package will work.
/// </summary>
public interface ICompatibilityChecker
{
    /// <summary>
    /// A text that stands for what this WpfStudio offers. It is another one as soon as that changes.
    /// </summary>
    string Platform { get; }

    /// <summary>
    /// The report on a package. It reads many files, so it belongs on a background thread.
    /// </summary>
    CompatibilityReport Check(VsixContents contents);
}
