using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions;
using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Shell.Tests.Gallery;

public sealed class GalleryDetailsViewModelTests
{
    private readonly FakeDesktop _desktop = new();
    private readonly FakeGallery _gallery = new();

    [Fact]
    public async Task ShowTellsWhatTheGalleryKnows()
    {
        _gallery.Details = _ => Task.FromResult<GalleryDetails?>(new GalleryDetails("MIT", [], new Uri("https://example.org/source"))
        {
            TargetNames = ["VS 2022", "VS 2022 (ARM64)", "VS 2026"],
            PackageSize = "27 KB"
        });
        var details = NewDetails();

        await ShowAsync(details, "Blue Steel");

        Assert.Equal("MIT", details.License);
        Assert.Contains(new GalleryFact("Size", "27 KB"), details.Facts);
        Assert.Contains(new GalleryFact("Made for", "VS 2022, VS 2026"), details.Facts);
        Assert.Equal("Source", Assert.Single(details.Links).Title);
    }

    [Fact]
    public async Task ShowSaysWhenThereIsNoLicense()
    {
        var details = NewDetails();

        await ShowAsync(details, "Blue Steel");

        Assert.StartsWith("Its publisher gave no licence.", details.License, StringComparison.Ordinal);
        Assert.Empty(details.Links);
    }

    [Fact]
    public async Task ShowCollectsTheScreenshotsAndOpensTheFirst()
    {
        _gallery.Details = _ => Task.FromResult<GalleryDetails?>(new GalleryDetails("MIT", [], null)
        {
            Readme = new Uri("https://example.org/readme.md")
        });
        var details = NewDetails(screenshots: 3);

        await ShowAsync(details, "Blue Steel");

        Assert.Equal(3, details.Screenshots.Count);
        Assert.Same(details.Screenshots.First(), details.Screenshot);
        Assert.True(details.HasScreenshots);
    }

    [Fact]
    public async Task ShowIgnoresAnAnswerThatComesTooLate()
    {
        var late = new TaskCompletionSource<GalleryDetails?>();
        _gallery.Details = extension => extension.Name == "Slow" ? late.Task : Task.FromResult<GalleryDetails?>(new GalleryDetails("MIT", [], null));
        var details = NewDetails();
        details.Show(NewRow("Slow"));
        var slow = details.LoadCommand.ExecutionTask ?? Task.CompletedTask;

        await ShowAsync(details, "Quick");
        late.SetResult(new GalleryDetails("Another licence", [], null));
        await slow;

        Assert.Equal("MIT", details.License);
    }

    [Fact]
    public async Task ShowSaysWhatWentWrong()
    {
        _gallery.Details = _ => Task.FromException<GalleryDetails?>(new GalleryException("No answer."));
        var details = NewDetails();

        await ShowAsync(details, "Blue Steel");

        Assert.Equal("No answer.", details.Problem);
        Assert.Contains(new GalleryFact("Version", "1.0"), details.Facts);
    }

    [Fact]
    public async Task OpenLinkOpensThePageInTheBrowser()
    {
        _gallery.Details = _ => Task.FromResult<GalleryDetails?>(new GalleryDetails("MIT", [], new Uri("https://example.org/source")));
        var details = NewDetails();
        await ShowAsync(details, "Blue Steel");

        details.OpenLinkCommand.Execute(details.Links.Single());

        Assert.Equal(["https://example.org/source"], _desktop.Opened);
    }

    private async Task ShowAsync(GalleryDetailsViewModel details, string name)
    {
        details.Show(NewRow(name));
        await (details.LoadCommand.ExecutionTask ?? Task.CompletedTask);
    }

    private GalleryRow NewRow(string name) =>
        new(new GalleryOffer(_gallery, new GalleryExtension(name, name, "Somebody", "1.0", new Uri("https://gallery.test/package.vsix"))), new FakePictures());

    private GalleryDetailsViewModel NewDetails(int screenshots = 0) =>
        new(new FakePictures { Screenshots = screenshots }, _desktop, new GalleryDownloadViewModel(new NoInstaller(), new WeakReferenceMessenger()));

    private sealed class NoInstaller : IExtensionInstaller
    {
        public Task<PackageReview> DownloadAsync(GalleryOffer offer, IProgress<double>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PackageReview> OpenAsync(string file, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<InstallResult> InstallAsync(PackageReview review, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<InstalledExtension?> CheckAgainAsync(InstalledExtension extension, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Discard(PackageReview review)
        {
        }
    }
}
