using System.IO.Compression;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Extensions;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Shell.Tests;

public sealed class GalleryPageTests : IDisposable
{
    private readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("WpfStudio-Gallery-");

    public void Dispose() => _data.Delete(recursive: true);

    [Fact]
    public async Task SearchSaysHowManyExtensionsMatch()
    {
        await using var services = NewServices(new GalleryListing([NewOffer("Blue Steel"), NewOffer("Rainbow Braces")], []));
        var gallery = services.GetRequiredService<GalleryViewModel>();

        await gallery.LoadCommand.ExecuteAsync(null);
        var all = gallery.Status;
        gallery.Query = "steel";

        Assert.Equal("2 extensions", all);
        Assert.Equal("1 of 2 extensions", gallery.Status);
        Assert.Equal("Blue Steel", Assert.Single(gallery.Rows).Extension.Name);
    }

    [Fact]
    public async Task SearchKeepsSayingWhichGalleryDidNotAnswer()
    {
        await using var services = NewServices(new GalleryListing([NewOffer("Blue Steel")], ["Ours didn't answer."]));
        var gallery = services.GetRequiredService<GalleryViewModel>();

        await gallery.LoadCommand.ExecuteAsync(null);
        gallery.Query = "steel";

        Assert.Equal("Ours didn't answer.", gallery.Status);
    }

    [Fact]
    public async Task InstalledPackOffersWhatItBringsOneByOne()
    {
        await using var services = NewServices(new GalleryListing([NewOffer("One")], []));
        var page = services.GetRequiredService<ExtensionsViewModel>();
        var file = Path.Combine(_data.FullName, "pack.vsix");
        await File.WriteAllBytesAsync(file, NewPackage("Pack", """{ "extensions": [{ "vsixId": "ONE", "name": "The first" }, { "vsixId": "Two", "name": "The second" }] }"""));
        services.GetRequiredService<IMessenger>().Send(new PackageReviewMessage(await services.GetRequiredService<IExtensionInstaller>().OpenAsync(file)));
        var named = page.Review?.Companions;

        await page.InstallCommand.ExecuteAsync(null);
        await (page.Companions.LoadCommand.ExecutionTask ?? Task.CompletedTask);
        var offered = page.Companions.Rows.Select(row => row.CanDownload).ToList();
        await page.Companions.DownloadCommand.ExecuteAsync(page.Companions.Rows.First());
        var reviewed = page.Review?.Title;
        await page.InstallCommand.ExecuteAsync(null);

        Assert.Equal(["The first", "The second"], named);
        Assert.True(page.Companions.IsShown);
        Assert.Equal("Pack brings these extensions together", page.Companions.Title);
        Assert.Equal([true, false], offered);
        Assert.Equal("One 1.0", reviewed);
        Assert.Equal("Installed 1.0", page.Companions.Rows.First().State);
        Assert.StartsWith("No gallery offers it.", page.Companions.Rows.Last().State, StringComparison.Ordinal);

        page.Companions.CloseCommand.Execute(null);

        Assert.False(page.Companions.IsShown);
    }

    [Fact]
    public async Task InstalledExtensionIsJudgedAgainAfterWpfStudioChanged()
    {
        await using var services = NewServices(new GalleryListing([], []));
        var store = services.GetRequiredService<IExtensionStore>();
        var file = Path.Combine(_data.FullName, "pack.vsix");
        await File.WriteAllBytesAsync(file, NewPackage("Pack", """{ "extensions": [{ "vsixId": "Two", "name": "The second" }] }"""));
        await store.InstallAsync(file, new InstallOptions { Compatibility = "Old words.", CheckedAgainst = "older" });
        var installed = services.GetRequiredService<InstalledExtensionsViewModel>();

        await installed.RefreshCommand.ExecuteAsync(null);
        var row = Assert.Single(installed.Items);

        Assert.True(row.HasCompanions);
        Assert.StartsWith("It is a pack", row.Note, StringComparison.Ordinal);
        Assert.Equal(row.Note, Assert.Single(store.Extensions).Compatibility);
        Assert.Null(await services.GetRequiredService<IExtensionInstaller>().CheckAgainAsync(row.Extension));
    }

    [Fact]
    public async Task InstalledExtensionsAreAllReadWhenTheListIsRefreshedTwice()
    {
        await using var services = NewServices(new GalleryListing([], []));
        var store = services.GetRequiredService<IExtensionStore>();
        foreach (var name in new[] { "First", "Second", "Third" })
        {
            var file = Path.Combine(_data.FullName, $"{name}.vsix");
            await File.WriteAllBytesAsync(file, NewPackage(name, """{ "extensions": [{ "vsixId": "Two", "name": "The second" }] }"""));
            await store.InstallAsync(file, new InstallOptions { Compatibility = "Old words.", CheckedAgainst = "older" });
        }

        var installed = services.GetRequiredService<InstalledExtensionsViewModel>();

        await Task.WhenAll(installed.RefreshCommand.ExecuteAsync(null), installed.RefreshCommand.ExecuteAsync(null));

        Assert.Equal(3, installed.Items.Count);
        Assert.All(installed.Items, row => Assert.True(row.HasCompanions));
        Assert.Equal("", installed.Status);
    }

    private static GalleryOffer NewOffer(string name) =>
        new(new FakeGallery(), new GalleryExtension(name, name, "Somebody", "1.0", new Uri("https://gallery.test/package.vsix")));

    private static byte[] NewPackage(string id, string pack = "")
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "extension.vsixmanifest", $"""
                <PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
                  <Metadata><Identity Id="{id}" Version="1.0" Language="en-US" Publisher="Somebody" /><DisplayName>{id}</DisplayName></Metadata>
                  <Installation><InstallationTarget Id="Microsoft.VisualStudio.Community" Version="[17.0,19.0)" /></Installation>
                </PackageManifest>
                """);
            if (pack.Length > 0)
            {
                Write(zip, "Extensions.vsext", pack);
            }
        }

        return stream.ToArray();
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(content);
    }

    private ServiceProvider NewServices(GalleryListing listing)
    {
        var services = new ServiceCollection().AddWpfStudio(new InlineDispatcher());
        services.Configure<StudioPaths>(paths => paths.DataDirectory = _data.FullName);
        services.AddSingleton<IGalleryCatalog>(new FakeCatalog(listing));

        return services.BuildServiceProvider();
    }

    private sealed class FakeCatalog(GalleryListing listing) : IGalleryCatalog
    {
        public IReadOnlyList<IExtensionGallery> Galleries => [];

        public IReadOnlyList<GallerySource> Added => [];

        public Task OpenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<GalleryListing> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(listing);

        public Task<string> AddAsync(GallerySource source, CancellationToken cancellationToken = default) => Task.FromResult("");

        public Task RemoveAsync(GallerySource source, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeGallery : IExtensionGallery
    {
        public string Name => "Test gallery";

        public Uri Address { get; } = new("https://gallery.test/");

        public Task<IReadOnlyList<GalleryExtension>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<GalleryExtension>>([]);

        public Task<GalleryDetails?> GetDetailsAsync(GalleryExtension extension, CancellationToken cancellationToken = default) => Task.FromResult<GalleryDetails?>(null);

        public Task DownloadAsync(GalleryExtension extension, Stream destination, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
            destination.WriteAsync(NewPackage(extension.Id), cancellationToken).AsTask();
    }
}
