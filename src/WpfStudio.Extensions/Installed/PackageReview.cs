using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Installed;

/// <summary>
/// A package that the user decides about: what it is, and how well it will work.
/// </summary>
/// <param name="File">The package's file.</param>
/// <param name="Contents">What is in it.</param>
/// <param name="Report">How well it will work.</param>
/// <param name="Gallery">The gallery it came from. Empty for a file the user chose.</param>
public sealed record PackageReview(string File, VsixContents Contents, CompatibilityReport Report, string Gallery);
