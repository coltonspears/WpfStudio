using WpfStudio.Core.Packages;

namespace WpfStudio.Core.Tests.Packages;

/// <summary>The readers against real `dotnet list package` output, captured with SDK 10.0.405 from throwaway solutions (see VALIDATION.md).</summary>
public sealed class PackageListTests
{
    internal static string Data(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Packages", "Data", name));
    private static PackageListReport Read(string name, int exitCode = 0) => PackageListReader.Read(exitCode, Data(name));

    [Fact]
    public void VersionsOrderReleasesAfterTheirPrereleasesAndNumbersNumerically()
    {
        string[] versions = ["2.0.0-beta.2", "1.9.0", "2.0.0-BETA.10", "1.10.0", "2.0.0", "2.0.0-alpha", "2.0.0-beta", "1.10.0.1", "2.0.0-rc.1+build.5"];
        Assert.Equal(["2.0.0", "2.0.0-rc.1+build.5", "2.0.0-BETA.10", "2.0.0-beta.2", "2.0.0-beta", "2.0.0-alpha", "1.10.0.1", "1.10.0", "1.9.0"],
            PackageVersions.SortNewestFirst(versions, includePrerelease: true));
        Assert.Equal(["2.0.0", "1.10.0.1", "1.10.0", "1.9.0"], PackageVersions.SortNewestFirst(versions, includePrerelease: false));
    }

    [Theory]
    [InlineData("1.0", "1.0.0.0", 0)]
    [InlineData("1.0.0+abc", "1.0.0+def", 0)]
    [InlineData("1.0.0-1", "1.0.0-alpha", -1)]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha", 1)]
    [InlineData("10.0.0", "9.99.99", 1)]
    [InlineData("[1.0,2.0)", "0.0.1", -1)]
    public void CompareFollowsNuGetSemVer(string x, string y, int sign) => Assert.Equal(sign, Math.Sign(PackageVersions.Compare(x, y)));

    [Theory]
    [InlineData("1.2.3", true)]
    [InlineData("9.0.0-preview.1.24080.9", true)]
    [InlineData("1.*", false)]
    [InlineData("[1.0,2.0)", false)]
    [InlineData("$(FooVersion)", false)]
    [InlineData("1.0.0 ", false)]
    public void ExactVersionsAreRecognized(string version, bool exact) => Assert.Equal(exact, PackageVersions.IsExact(version));

    [Theory]
    [InlineData("10.0.405", true)]
    [InlineData("7.0.200", true)]
    [InlineData("7.0.100", false)]
    [InlineData("6.0.428\n", false)]
    [InlineData("", false)]
    public void SdkVersionsAreCheckedAgainstTheFirstWithJsonLists(string sdk, bool supported) =>
        Assert.Equal(supported, PackageVersions.IsAtLeast(sdk, PackageListReader.MinimumJsonSdk));

    [Fact]
    public void OutdatedGroupsByPackageAcrossProjectsAndFrameworks()
    {
        var report = Read("outdated.json");
        Assert.Equal(["https://api.nuget.org/v3/index.json"], report.Sources);
        var rows = PackageSummaries.Updates(report);
        Assert.Equal(["Humanizer.Core", "Newtonsoft.Json", "System.Net.Http"], rows.Select(row => row.Id));
        var json = rows[1];
        Assert.Equal("13.0.4", json.LatestVersion);
        Assert.Equal(["13.0.1", "12.0.1"], json.CurrentVersions);
        // A multi-targeting project is one usage, naming both frameworks.
        Assert.Equal(2, json.Usages.Count);
        Assert.Equal(("A", "net10.0, net8.0", "12.0.1"), (json.Usages[0].ProjectName, json.Usages[0].Frameworks, json.Usages[0].ResolvedVersion));
        Assert.Equal(("B", "13.0.1"), (json.Usages[1].ProjectName, json.Usages[1].ResolvedVersion));
    }

    [Fact]
    public void HighestMinorKeepsEachProjectWithinItsMajorVersion()
    {
        var rows = PackageSummaries.Updates(Read("outdated-minor.json"));
        Assert.DoesNotContain(rows, row => row.Id == "Humanizer.Core");
        // A is offered 12.0.3 and B 13.0.4: two rows, so updating A never crosses the major version that was asked to be kept.
        Assert.Equal(["Newtonsoft.Json 12.0.3 A", "Newtonsoft.Json 13.0.4 B", "System.Net.Http 4.3.4 A"],
            rows.Select(row => $"{row.Id} {row.LatestVersion} {string.Join(",", row.Usages.Select(u => u.ProjectName))}"));
        Assert.Equal(3, PackageSummaries.Updates(Read("outdated-patch-pre.json")).Count);
    }

    [Fact]
    public void ProjectsWithoutResultsHaveNoFrameworksAndNoRows()
    {
        var report = Read("outdated.json");
        Assert.Empty(report.Projects.Single(project => project.Name == "C").Frameworks);
        var none = Read("vulnerable-none.json");
        Assert.Equal("B", Assert.Single(none.Projects).Name);
        Assert.Empty(PackageSummaries.Vulnerabilities(none));
        Assert.Empty(PackageSummaries.Deprecations(Read("deprecated-none.json")));
    }

    [Fact]
    public void VulnerableTopLevelAndTransitivePackagesAreSeparateRowsBySeverity()
    {
        var rows = PackageSummaries.Vulnerabilities(Read("vulnerable-transitive.json"));
        Assert.Equal(["Newtonsoft.Json 10.0.2", "Newtonsoft.Json 12.0.1", "System.Net.Http 4.3.0"], rows.Select(row => $"{row.Id} {row.Version}"));
        Assert.All(rows, row => Assert.Equal("High", row.Severity));
        var transitive = rows[0];
        Assert.True(transitive.IsTransitiveOnly);
        Assert.Equal("C", Assert.Single(transitive.Usages).ProjectName);
        Assert.Equal(["https://github.com/advisories/GHSA-5crp-9r3c-p9vr"], transitive.AdvisoryUrls);
        Assert.False(rows[1].IsTransitiveOnly);
        Assert.Equal("net10.0, net8.0", Assert.Single(rows[1].Usages).Frameworks);
    }

    [Fact]
    public void SeverityRanksWorstFirst()
    {
        Assert.True(PackageAdvisory.SeverityRank("Critical") > PackageAdvisory.SeverityRank("high"));
        Assert.True(PackageAdvisory.SeverityRank("Moderate") > PackageAdvisory.SeverityRank("Low"));
        Assert.Equal(0, PackageAdvisory.SeverityRank("Unknown"));
    }

    [Fact]
    public void DeprecatedPackagesCarryTheReasonAndTheAlternative()
    {
        var deprecations = PackageSummaries.Deprecations(Read("deprecated.json"));
        var storage = Assert.Single(deprecations).Value;
        Assert.Equal("WindowsAzure.Storage", storage.Id);
        Assert.Equal(["Legacy"], storage.Reasons);
        Assert.Equal("Azure.Storage.Common", storage.Alternative!.Id);
        Assert.Equal("Deprecated (Legacy); use Azure.Storage.Common instead", storage.Text);
    }

    [Fact]
    public void ConsolidationFindsDirectReferencesAtDifferentVersionsOnly()
    {
        var row = Assert.Single(PackageSummaries.Consolidation(Read("cpm-list.json")));
        Assert.Equal("Newtonsoft.Json", row.Id);
        Assert.Equal(["13.0.1", "12.0.1"], row.Versions);
        Assert.Equal(["App", "Lib"], row.Usages.Select(usage => usage.ProjectName));
        // Transitive packages are not the project's to consolidate, and one project at one version across frameworks is consistent.
        Assert.Empty(PackageSummaries.Consolidation(Read("transitive-A.json")));
    }

    [Fact]
    public void TransitiveListingKeepsTransitivePackagesApart()
    {
        var framework = Read("transitive-A.json").Projects[0].Frameworks.Single(f => f.Framework == "net10.0");
        Assert.Equal(3, framework.Packages.Count(p => !p.IsTransitive));
        Assert.Contains(framework.Packages, p => p.IsTransitive && p.Id == "NETStandard.Library" && p.RequestedVersion is null && p.ResolvedVersion == "1.6.1");
    }

    [Fact]
    public void AProjectWithoutAssetsGivesTheSdksProblemText()
    {
        var error = Assert.Throws<PackageListException>(() => Read("error-not-restored.json", exitCode: 1));
        Assert.Contains("No assets file was found", error.Message);
        Assert.Contains("Run restore", error.Message);
        Assert.DoesNotContain("\"problems\"", error.Message);
    }

    [Fact]
    public void AFailedRunThatStillListedProjectsKeepsItsProblemsAsWarnings()
    {
        var mixed = Data("outdated.json").Replace("\"sources\"", "\"problems\": [{\"project\":\"/work/cap/D/D.csproj\",\"level\":\"error\",\"text\":\"No assets file was found for D.\"}],\n  \"sources\"", StringComparison.Ordinal);
        var report = PackageListReader.Read(1, mixed);
        Assert.Equal(3, PackageSummaries.Updates(report).Count);
        Assert.Equal("No assets file was found for D.", report.ProblemText);
    }

    [Fact]
    public void ANoticeBeforeTheJsonIsSkipped()
    {
        var report = PackageListReader.Read(0, "Workload updates are available. Run {dotnet workload update}.\r\n" + Data("deprecated.json"));
        Assert.Equal(3, report.Projects.Count);
    }

    [Theory]
    [InlineData("Unrecognized command or argument '--format'", "")]
    [InlineData("", "error: Unknown option '--format'")]
    public void AnSdkWithoutJsonListsIsNamedInsteadOfAParseError(string output, string error)
    {
        var exception = Assert.Throws<PackageListException>(() => PackageListReader.Read(1, output, error, "6.0.428"));
        Assert.Contains("7.0.200", exception.Message);
        Assert.Contains("SDK 6.0.428", exception.Message);
    }

    [Theory]
    [InlineData(0, "", "")]
    [InlineData(1, "error: the project file could not be loaded", "")]
    [InlineData(1, "{ not json", "")]
    public void OutputWithoutAReportSaysWhatWentWrong(int exitCode, string output, string error)
    {
        var exception = Assert.Throws<PackageListException>(() => PackageListReader.Read(exitCode, output, error));
        Assert.NotEmpty(exception.Message);
        if (output.Length > 0) Assert.Contains(output.Trim(), exception.Message);
    }
}
