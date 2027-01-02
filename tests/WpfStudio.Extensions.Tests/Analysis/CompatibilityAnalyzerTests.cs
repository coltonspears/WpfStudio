using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Packages;
using WpfStudio.Extensions.Registration;

namespace WpfStudio.Extensions.Tests.Analysis;

public sealed class CompatibilityAnalyzerTests
{
    private const string StandIn = "Microsoft.VisualStudio.Shell.15.0";

    [Theory]
    [InlineData("Microsoft", CompatibilityVerdict.Refused)]
    [InlineData("Microsoft DevLabs", CompatibilityVerdict.Refused)]
    [InlineData("GitHub", CompatibilityVerdict.Refused)]
    [InlineData("Microsofty", CompatibilityVerdict.Good)]
    [InlineData("Ada", CompatibilityVerdict.Good)]
    public void AnalyzeRefusesPublishersWhoseTermsForbidIt(string publisher, CompatibilityVerdict expected) =>
        Assert.Equal(expected, Analyze(Contents([], publisher)).Verdict);

    [Fact]
    public void AnalyzeMissingPartInALibraryIsNoReasonAgainstIt()
    {
        var report = Analyze(Contents([Assembly("Main"), Assembly("Library", Missing("Gone"))]));

        Assert.Equal(CompatibilityVerdict.Good, report.Verdict);
        Assert.False(Assert.Single(report.Findings).IsInOwnCode);
    }

    [Fact]
    public void AnalyzeFewMissingPartsIsPartly()
    {
        var used = Enumerable
            .Range(0, 9)
            .Select(_ => Works())
            .Select((use, index) => use with { Signature = index.ToString() });
        var report = Analyze(Contents([Assembly("Main", [.. used, Missing("Gone")])]));

        Assert.Equal(CompatibilityVerdict.Partly, report.Verdict);
    }

    [Fact]
    public void AnalyzeMostlyMissingIsPoor() => Assert.Equal(CompatibilityVerdict.Poor, Analyze(Contents([Assembly("Main", Works(), Missing("Gone"))])).Verdict);

    [Fact]
    public void AnalyzeMissingTypeListsNoMembers()
    {
        var member = new ApiUse(StandIn, "Gone", "Do", "System.Void()", ApiUseKind.Method);

        Assert.Equal(ApiUseKind.Type, Assert.Single(Analyze(Contents([Assembly("Main", Missing("Gone"), member)])).Findings).Use.Kind);
    }

    [Fact]
    public void AnalyzePackSaysThatItDoesNothingByItself()
    {
        var contents = Contents([Assembly("Main", Works())]) with { PackMembers = [new Companion("One.1", "One"), new Companion("Two.2", "Two")] };

        var report = Analyze(contents);

        Assert.Equal(CompatibilityVerdict.Good, report.Verdict);
        Assert.Contains("brings together 2 other extensions", report.Summary);
    }

    [Theory]
    [InlineData("Microsoft.VisualStudio.Product.Ssms", CompatibilityVerdict.Poor)]
    [InlineData("Microsoft.VisualStudio.Community", CompatibilityVerdict.Good)]
    public void AnalyzeExtensionForAnotherProductSaysSo(string product, CompatibilityVerdict expected)
    {
        var contents = Contents([Assembly("Main", Works())]);
        var manifest = contents.Manifest with { Targets = [new VsixInstallationTarget(product, VersionRange.Parse("[17.0,)"), null)] };

        Assert.Equal(expected, Analyze(contents with { Manifest = manifest }).Verdict);
    }

    [Fact]
    public void AnalyzeSampleForWpfStudioIsGood()
    {
        using var catalog = PlatformCatalog.OfThisProcess([]);

        var report = new CompatibilityAnalyzer(catalog).Analyze(VsixInspector.Inspect(Path.Combine(AppContext.BaseDirectory, "TodoExtension.vsix")));

        Assert.Equal(CompatibilityVerdict.Good, report.Verdict);
        Assert.Empty(report.Findings);
    }

    [Theory]
    [InlineData(VsixAsset.StudioType, 1)]
    [InlineData(VsixAsset.MefComponentType, 0)]
    public void AnalyzeLibraryInThePackageCountsOnlyWhenItIsUsed(string assetType, int findings)
    {
        // WpfStudio's own copy is used by extensions made for it, and that one doesn't have what the package's copy may have.
        var newer = new ApiUse("CommunityToolkit.Mvvm", "CommunityToolkit.Mvvm.NewInThePackage", "", "", ApiUseKind.Type);
        var contents = Contents([Assembly("Main", newer), Assembly("CommunityToolkit.Mvvm")]);

        var report = Analyze(contents with { Manifest = contents.Manifest with { Assets = [new VsixAsset(assetType, "Main.dll")] } });

        Assert.Equal(findings, report.Findings.Count);
    }

    private static ApiUse Works() => new(StandIn, typeof(MarkedStandIn).FullName ?? "", "", "", ApiUseKind.Type);

    private static ApiUse Missing(string type) => new(StandIn, type, "", "", ApiUseKind.Type);

    private static AssemblyUse Assembly(string name, params ApiUse[] uses) => new(name, "", [], uses);

    private static VsixContents Contents(AssemblyUse[] assemblies, string publisher = "Ada") => new()
    {
        Manifest = new VsixManifest { Id = "a", Version = "1.0", DisplayName = "A", Publisher = publisher },
        Assemblies = assemblies,
        Registration = new ExtensionRegistration { Packages = [new PackageRegistration(Guid.NewGuid(), "", "", "Main.dll", true)] }
    };

    private static CompatibilityReport Analyze(VsixContents contents)
    {
        using var catalog = new PlatformCatalog([], [typeof(MarkedStandIn).Assembly.Location]);

        return new CompatibilityAnalyzer(catalog).Analyze(contents);
    }
}
