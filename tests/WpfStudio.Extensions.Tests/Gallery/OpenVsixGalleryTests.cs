using System.Net.Http;
using System.Text;
using WpfStudio.Extensions.Gallery;

namespace WpfStudio.Extensions.Tests.Gallery;

public sealed class OpenVsixGalleryTests
{
    private const string ListAddress = "https://www.vsixgallery.com/api";

    private const string Item = """
        { "id": "sample.id", "name": "Sample", "description": "Does things", "author": "Ada", "version": "1.2", "icon": "/extensions/sample.id/icon.png",
          "tags": "one; two", "datePublished": "2026-12-31T08:18:24Z", "detailsLink": "/extension/sample.id", "downloadLink": "/extensions/sample.id/Sample%20v1.2.vsix" }
        """;

    [Fact]
    public async Task ListAsyncReadsWhatTheGallerySends()
    {
        var extension = Assert.Single(await NewGallery((ListAddress, $"[{Item}]")).ListAsync());

        Assert.Equal("Sample", extension.Name);
        Assert.Equal(["one", "two"], extension.Tags);
        Assert.Equal("https://www.vsixgallery.com/extensions/sample.id/Sample%20v1.2.vsix", extension.Download.AbsoluteUri);
        Assert.Equal("https://www.vsixgallery.com/extension/sample.id", extension.Page?.AbsoluteUri);
    }

    [Theory]
    [InlineData("\"author\": \"Ada\"", "\"author\": \"Microsoft\"")]
    [InlineData("\"/extensions/sample.id/Sample%20v1.2.vsix\"", "\"https://elsewhere.example/a.vsix\"")]
    [InlineData("\"/extensions/sample.id/Sample%20v1.2.vsix\"", "\"//elsewhere.example/a.vsix\"")]
    [InlineData("\"/extensions/sample.id/Sample%20v1.2.vsix\"", "null")]
    public async Task ListAsyncLeavesOutWhatMayNotBeInstalled(string original, string changed) =>
        Assert.Empty(await NewGallery((ListAddress, $"[{Item.Replace(original, changed)}]")).ListAsync());

    [Fact]
    public async Task GetDetailsAsyncHasTheLicenseAndTargets()
    {
        var gallery = NewGallery(
            (ListAddress, $"[{Item}]"),
            (ListAddress + "/sample.id", """{ "license": "MIT", "repo": "https://example.org/r", "installationTargets": [{ "identifier": "Microsoft.VisualStudio.Community", "versionRange": "[17.0,18.0)", "productArchitecture": "amd64" }] }"""));
        var details = await gallery.GetDetailsAsync((await gallery.ListAsync()).Single());

        Assert.Equal("MIT", details?.License);
        Assert.Equal("https://example.org/r", details?.Repository?.AbsoluteUri);
        Assert.Equal("amd64", Assert.Single(details?.Targets ?? []).Architecture);
    }

    [Fact]
    public async Task GetDetailsAsyncHasTheSizeTheProductsAndThePages()
    {
        var gallery = NewGallery(
            (ListAddress, $"[{Item}]"),
            (ListAddress + "/sample.id", """
                { "formattedFileSize": "27 KB", "friendlyTargets": ["VS 2022", "VS 2026"], "readmeUrl": "https://example.org/readme.md", "issueTracker": "https://example.org/issues",
                  "releaseNotesUrl": "javascript:alert(1)" }
                """));
        var details = await gallery.GetDetailsAsync((await gallery.ListAsync()).Single());

        Assert.Equal("27 KB", details?.PackageSize);
        Assert.Equal(["VS 2022", "VS 2026"], details?.TargetNames);
        Assert.Equal("https://example.org/readme.md", details?.Readme?.AbsoluteUri);
        Assert.Equal("https://example.org/issues", details?.Issues?.AbsoluteUri);
        Assert.Null(details?.ReleaseNotes);
    }

    [Fact]
    public async Task DownloadAsyncCopiesThePackageAndReports()
    {
        var gallery = NewGallery((ListAddress, $"[{Item}]"), ("https://www.vsixgallery.com/extensions/sample.id/Sample%20v1.2.vsix", "the package"));
        var progress = new LastReport();
        using var target = new MemoryStream();
        await gallery.DownloadAsync((await gallery.ListAsync()).Single(), target, progress);

        Assert.Equal("the package", Encoding.UTF8.GetString(target.ToArray()));
        Assert.Equal(1, progress.Value);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData(null)]
    public async Task ListAsyncFailureIsInWordsForTheUser(string? answer)
    {
        var gallery = answer is null ? NewGallery() : NewGallery((ListAddress, answer));
        var error = await Assert.ThrowsAsync<GalleryException>(() => gallery.ListAsync());

        Assert.StartsWith("The Open VSIX Gallery", error.Message);
    }

    private static OpenVsixGallery NewGallery(params (string Address, string Answer)[] answers) =>
        new(new HttpClient(new CannedHandler(answers.ToDictionary(item => item.Address, item => item.Answer))));

    private sealed class LastReport : IProgress<double>
    {
        public double Value { get; private set; }

        public void Report(double value) => Value = value;
    }
}
