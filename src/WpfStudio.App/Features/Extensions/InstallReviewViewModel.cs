using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// What the user sees of a package before deciding to install it.
/// </summary>
/// <param name="package">The package.</param>
/// <param name="pictures">Reads its icon.</param>
public sealed partial class InstallReviewViewModel(PackageReview package, IExtensionPictures pictures) : ObservableObject
{
    private const int MaxFindings = 200;

    /// <summary>
    /// The package.
    /// </summary>
    public PackageReview Package { get; } = package;

    /// <summary>
    /// The extension's name and version.
    /// </summary>
    public string Title => $"{Package.Contents.Manifest.DisplayName} {Package.Contents.Manifest.Version}";

    /// <summary>
    /// Its icon, once it is read.
    /// </summary>
    [ObservableProperty]
    public partial ImageSource? Picture { get; private set; }

    /// <summary>
    /// Who made it and where it came from.
    /// </summary>
    public string Origin
    {
        get
        {
            var from = Package.Gallery.Length == 0 ? "from a file" : $"from the {Package.Gallery}";
            var signature = Package.Contents.IsSigned ? "It carries a signature, which WpfStudio doesn't check." : "It isn't signed.";

            return $"By {Package.Contents.Manifest.Publisher}, {from}. {signature}";
        }
    }

    /// <summary>
    /// The verdict in a few words.
    /// </summary>
    public string Verdict => Package.Report.Verdict switch
    {
        CompatibilityVerdict.Good    => "Should work",
        CompatibilityVerdict.Partly  => "Should work in part",
        CompatibilityVerdict.Poor    => "Probably won't work",
        CompatibilityVerdict.Refused => "Not allowed here",
        _                            => ""
    };

    /// <summary>
    /// The icon for the verdict.
    /// </summary>
    public string VerdictIcon => Package.Report.Verdict switch
    {
        CompatibilityVerdict.Good   => "Check",
        CompatibilityVerdict.Partly => "Warning",
        _                           => "Error"
    };

    /// <summary>
    /// The verdict in one or two sentences.
    /// </summary>
    public string Summary => Package.Report.Summary;

    /// <summary>
    /// What doesn't fully work, as lines of text.
    /// </summary>
    public IReadOnlyList<string> Findings { get; } = [.. package.Report.Findings.Take(MaxFindings).Select(TextOf)];

    /// <summary>
    /// The other extensions that it brings together or needs, as lines of text.
    /// </summary>
    public IReadOnlyList<string> Companions { get; } = [.. package.Contents.Companions.Select(companion => companion.IsNeeded ? $"{companion.Name}. It doesn't work without this one." : companion.Name)];

    /// <summary>
    /// Whether there are such others.
    /// </summary>
    public bool HasCompanions => Companions.Count > 0;

    /// <summary>
    /// What was wrong with the package itself.
    /// </summary>
    public string Problems { get; } = string.Join(Environment.NewLine, package.Contents.Problems);

    /// <summary>
    /// The text of its licence.
    /// </summary>
    public string License { get; } = package.Contents.LicenseText.Length > 0
        ? package.Contents.LicenseText
        : "The package brings no licence text. Without one, its publisher hasn't said what you may do with it.";

    /// <summary>
    /// Whether it may be installed.
    /// </summary>
    public bool CanInstall => Package.Report.CanInstall;

    [RelayCommand]
    private async Task LoadPictureAsync() => Picture ??= await pictures.ReadIconAsync(Package.File, Package.Contents.Manifest.Icon);

    private static string TextOf(ApiFinding finding)
    {
        var state = finding.Support switch
        {
            ApiSupport.Partial     => "Works partly",
            ApiSupport.Unsupported => "Not supported",
            _                      => "Missing"
        };
        var user = finding.IsInOwnCode ? "" : $" (used by {string.Join(", ", finding.UsedBy)})";

        return finding.Note.Length == 0
            ? $"{state}: {finding.Use.DisplayName}{user}"
            : $"{state}: {finding.Use.DisplayName}{user}. {finding.Note}";
    }
}
