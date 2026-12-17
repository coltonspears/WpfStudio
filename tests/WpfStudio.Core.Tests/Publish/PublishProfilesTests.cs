using System.Text;
using WpfStudio.Core.Projects.Publish;

namespace WpfStudio.Core.Tests.Publish;

/// <summary>Visual Studio's folder profiles read, and written back without losing what this IDE does not understand.</summary>
public sealed class PublishProfilesTests : IDisposable
{
    /// <summary>As Visual Studio 2022 writes a folder profile (UTF-8 with a byte order mark, CRLF), plus a comment and an element of the user's own.</summary>
    internal const string VisualStudioProfile =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
        "<!--\r\n" +
        "https://go.microsoft.com/fwlink/?LinkID=208121.\r\n" +
        "-->\r\n" +
        "<Project>\r\n" +
        "  <PropertyGroup>\r\n" +
        "    <Configuration>Release</Configuration>\r\n" +
        "    <Platform>Any CPU</Platform>\r\n" +
        "    <PublishDir>bin\\Release\\net8.0-windows\\publish\\win-x64\\</PublishDir>\r\n" +
        "    <PublishProtocol>FileSystem</PublishProtocol>\r\n" +
        "    <_TargetId>Folder</_TargetId>\r\n" +
        "    <TargetFramework>net8.0-windows</TargetFramework>\r\n" +
        "    <RuntimeIdentifier>win-x64</RuntimeIdentifier>\r\n" +
        "    <SelfContained>false</SelfContained>\r\n" +
        "    <!-- Signed by the release pipeline. -->\r\n" +
        "    <SignOutput>true</SignOutput>\r\n" +
        "    <PublishSingleFile>false</PublishSingleFile>\r\n" +
        "    <PublishReadyToRun>false</PublishReadyToRun>\r\n" +
        "  </PropertyGroup>\r\n" +
        "</Project>";

    private readonly string _folder = Directory.CreateTempSubdirectory("wpfstudio-publish-profiles-").FullName;
    private static readonly PublishProjectFacts Facts = PublishRulesTests.Facts();

    public void Dispose() => Directory.Delete(_folder, true);

    private static PublishProfileFile Profile(string text = VisualStudioProfile, string name = "FolderProfile") => PublishProfiles.Parse(name, Path.Combine("Properties", "PublishProfiles", name + ".pubxml"), text);

    [Fact]
    public void AFolderProfileIsReadOverTheProjectsOwnSettings()
    {
        var profile = Profile();
        Assert.True(profile.IsSupported);
        var settings = PublishProfiles.Apply(Facts.Baseline, profile);
        Assert.Equal(("Release", "net8.0-windows", "win-x64", false, false, false), (settings.Configuration, settings.TargetFramework, settings.RuntimeIdentifier, settings.SelfContained, settings.SingleFile, settings.ReadyToRun));
        Assert.Equal("bin\\Release\\net8.0-windows\\publish\\win-x64\\", settings.OutputFolder);
        Assert.Equal(PublishDebugSymbols.Separate, settings.DebugSymbols);
        var old = PublishProfiles.Apply(Facts.Baseline, Profile(VisualStudioProfile.Replace("PublishDir>", "PublishUrl>", StringComparison.Ordinal)));
        Assert.Equal("bin\\Release\\net8.0-windows\\publish\\win-x64\\", old.OutputFolder);
    }

    [Theory]
    [InlineData("<PublishProtocol>ClickOnce</PublishProtocol>", "ClickOnce")]
    [InlineData("<WebPublishMethod>MSDeploy</WebPublishMethod>", "Web Deploy")]
    [InlineData("<WebPublishMethod>Container</WebPublishMethod>", "container")]
    public void ProfilesThatDoNotPublishToAFolderAreListedAsNotSupported(string method, string named)
    {
        var profile = Profile($"<Project>\r\n  <PropertyGroup>\r\n    {method}\r\n  </PropertyGroup>\r\n</Project>");
        Assert.False(profile.IsSupported);
        Assert.Contains(named, profile.Problem);
        Assert.Contains("not supported here", profile.Problem);
        Assert.False(Profile("<Project><PropertyGroup></PropertyGroup></Project>", "Release; rm").IsSupported);
        Assert.True(Profile("<Project><PropertyGroup></PropertyGroup></Project>", "Release x64").IsSupported);
    }

    [Fact]
    public void WritingBackKeepsCommentsUnknownElementsTheDeclarationAndCrlf()
    {
        var settings = PublishProfiles.Apply(Facts.Baseline, Profile()) with { SelfContained = true, SingleFile = true, CompressSingleFile = true };
        var written = PublishProfiles.Write(VisualStudioProfile, settings, Facts.Baseline);
        var expected = VisualStudioProfile
            .Replace("<SelfContained>false</SelfContained>", "<SelfContained>true</SelfContained>", StringComparison.Ordinal)
            .Replace("<PublishSingleFile>false</PublishSingleFile>", "<PublishSingleFile>true</PublishSingleFile>", StringComparison.Ordinal)
            .Replace("<PublishReadyToRun>false</PublishReadyToRun>\r\n", "<PublishReadyToRun>false</PublishReadyToRun>\r\n    <EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>\r\n", StringComparison.Ordinal);
        Assert.Equal(expected, written);
        // Nothing changed: the text is left exactly as it was.
        Assert.Equal(VisualStudioProfile, PublishProfiles.Write(VisualStudioProfile, PublishProfiles.Apply(Facts.Baseline, Profile()), Facts.Baseline));
    }

    [Fact]
    public void PortableRemovesTheRuntimeAndAnOldProfileKeepsPublishUrl()
    {
        var old = VisualStudioProfile.Replace("PublishDir>", "PublishUrl>", StringComparison.Ordinal);
        var settings = PublishProfiles.Apply(Facts.Baseline, Profile(old)) with { RuntimeIdentifier = "", OutputFolder = "bin\\portable\\" };
        var written = PublishProfiles.Write(old, settings, Facts.Baseline);
        Assert.DoesNotContain("RuntimeIdentifier", written);
        Assert.Contains("    <PublishUrl>bin\\portable\\</PublishUrl>\r\n", written);
        Assert.DoesNotContain("PublishDir", written);
        Assert.Contains("<SignOutput>true</SignOutput>", written);
    }

    [Fact]
    public async Task SavingAnExistingFileKeepsItsByteOrderMarkAndLineEndings()
    {
        var path = Path.Combine(_folder, "Properties", "PublishProfiles", "FolderProfile.pubxml");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(VisualStudioProfile)]);
        var settings = PublishProfiles.Apply(Facts.Baseline, Profile()) with { ReadyToRun = true };

        var saved = await PublishProfiles.SaveAsync(path, settings, Facts.Baseline, CancellationToken.None);

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal(VisualStudioProfile.Replace("<PublishReadyToRun>false<", "<PublishReadyToRun>true<", StringComparison.Ordinal), text);
        Assert.Equal(settings, PublishProfiles.Apply(Facts.Baseline, saved));
    }

    [Fact]
    public async Task ANewProfileReadsBackAsTheSettingsItWasSavedFrom()
    {
        var path = PublishProfiles.PathOf(Path.Combine(_folder, "Shop App"), "Release x64");
        var settings = Facts.Baseline with { SelfContained = true, RuntimeIdentifier = "win-x64", SingleFile = true, IncludeNativeLibraries = true, DebugSymbols = PublishDebugSymbols.None, OutputFolder = "bin\\ship\\", DeleteExistingFiles = true };

        var saved = await PublishProfiles.SaveAsync(path, settings, Facts.Baseline, CancellationToken.None);

        Assert.True(saved.IsSupported);
        Assert.Equal("Release x64", saved.Name);
        Assert.Equal(settings, PublishProfiles.Apply(Facts.Baseline, saved));
        var text = await File.ReadAllTextAsync(path);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n", text);
        Assert.Contains("    <PublishProtocol>FileSystem</PublishProtocol>\r\n", text);
        Assert.Contains("    <RuntimeIdentifier>win-x64</RuntimeIdentifier>\r\n", text);
        Assert.DoesNotContain("\n\n", text);
        var listed = Assert.Single(await PublishProfiles.ListAsync(Path.Combine(_folder, "Shop App"), CancellationToken.None));
        Assert.Equal("Release x64", listed.Name);
    }

    [Fact]
    public async Task AProfileWithLfLineEndingsKeepsThemAndOnlyTheChangedValueMoves()
    {
        var path = Path.Combine(_folder, "Lf.pubxml");
        await File.WriteAllTextAsync(path, "<Project>\n  <PropertyGroup>\n    <Configuration>Debug</Configuration>\n  </PropertyGroup>\n</Project>\n");
        await PublishProfiles.SaveAsync(path, Facts.Baseline with { Configuration = "Release" }, Facts.Baseline, CancellationToken.None);
        Assert.Equal("<Project>\n  <PropertyGroup>\n    <Configuration>Release</Configuration>\n  </PropertyGroup>\n</Project>\n", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public void PortableOverARuntimeTheProjectDeclaresIsWrittenAsAnEmptyRuntimeAndReadBackAsPortable()
    {
        var project = Facts.Baseline with { RuntimeIdentifier = "win-x64" };
        var settings = PublishProfiles.Apply(project, Profile()) with { RuntimeIdentifier = "" };

        var written = PublishProfiles.Write(VisualStudioProfile, settings, project);

        Assert.Equal(VisualStudioProfile.Replace("<RuntimeIdentifier>win-x64</RuntimeIdentifier>", "<RuntimeIdentifier></RuntimeIdentifier>", StringComparison.Ordinal), written);
        Assert.Equal("", PublishProfiles.Apply(project, Profile(written)).RuntimeIdentifier);
        // Written again, it stays as it is.
        Assert.Equal(written, PublishProfiles.Write(written, settings, project));
    }

    [Fact]
    public async Task SavingPortableIntoAProfileWithoutARuntimeKeepsPortableAndTheCommandAgrees()
    {
        var project = Facts.Baseline with { RuntimeIdentifier = "win-x64" };
        var facts = Facts with { Baseline = project };
        var text = VisualStudioProfile.Replace("    <RuntimeIdentifier>win-x64</RuntimeIdentifier>\r\n", "", StringComparison.Ordinal);
        Assert.DoesNotContain("RuntimeIdentifier", text);
        var path = Path.Combine(_folder, "Portable.pubxml");
        await File.WriteAllTextAsync(path, text);
        var before = PublishProfiles.Apply(project, Profile(text, "Portable"));
        Assert.Equal("win-x64", before.RuntimeIdentifier);
        var portable = before with { RuntimeIdentifier = "" };
        // Not saved yet: the command clears the project's runtime itself.
        Assert.Contains("-p:RuntimeIdentifier=", PublishCommandLine.Arguments(facts, portable, before, "Portable"));

        var saved = await PublishProfiles.SaveAsync(path, portable, project, CancellationToken.None);

        Assert.Contains("<RuntimeIdentifier></RuntimeIdentifier>", await File.ReadAllTextAsync(path));
        var reloaded = PublishProfiles.Apply(project, saved);
        Assert.Equal("", reloaded.RuntimeIdentifier);
        // Saved: the profile says Portable, so the command passes no runtime and no -r.
        var arguments = PublishCommandLine.Arguments(facts, reloaded, reloaded, "Portable");
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("-p:RuntimeIdentifier", StringComparison.Ordinal) || argument == "-r");
    }

    [Fact]
    public void PortableWithoutAProjectRuntimeStillRemovesTheProfilesRuntime()
    {
        var written = PublishProfiles.Write(VisualStudioProfile, PublishProfiles.Apply(Facts.Baseline, Profile()) with { RuntimeIdentifier = "" }, Facts.Baseline);
        Assert.DoesNotContain("RuntimeIdentifier", written);
        Assert.Equal("", PublishProfiles.Apply(Facts.Baseline, Profile(written)).RuntimeIdentifier);
    }
}
