using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Extensions;
using WpfStudio.App.Features.Extensions.Messages;
using WpfStudio.App.Features.Extensions.Pictures;
using WpfStudio.App.Services;
using WpfStudio.Core;
using WpfStudio.Extensions.Gallery;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Shell.Tests.Gallery;

public sealed class GalleryViewModelTests : IDisposable
{
    private readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("WpfStudio-Gallery-");
    private readonly FakeGallery _gallery = new();

    public void Dispose() => _data.Delete(recursive: true);

    [Fact]
    public async Task LoadingChoosesTheFirstExtensionAndAsksAboutItOnce()
    {
        _gallery.Offer("Old", daysOld: 9);
        _gallery.Offer("New");
        await using var services = NewServices();

        var page = await LoadAsync(services);

        Assert.Equal(["New", "Old"], NamesIn(page));
        Assert.Equal("New", page.Details.Row?.Extension.Name);
        Assert.Equal(["New"], _gallery.Asked);
    }

    [Theory]
    [InlineData(GalleryOrder.Newest, "Cherry", "Apple", "Banana")]
    [InlineData(GalleryOrder.Name, "Apple", "Banana", "Cherry")]
    [InlineData(GalleryOrder.Publisher, "Banana", "Apple", "Cherry")]
    public async Task OrderSortsTheList(GalleryOrder order, params string[] expected)
    {
        _gallery.Offer("Apple", "Zoe", daysOld: 2);
        _gallery.Offer("Banana", "Ada", daysOld: 3);
        _gallery.Offer("Cherry", "Zoe", daysOld: 1);
        await using var services = NewServices();
        var page = await LoadAsync(services);

        page.Order = order;

        Assert.Equal(expected, NamesIn(page));
    }

    [Fact]
    public async Task TopicsAreTheTagsOfSeveralExtensionsAndFilterTheList()
    {
        _gallery.Offer("One", tags: ["Theme", "rare"]);
        _gallery.Offer("Two", tags: ["theme", "THEME"]);
        _gallery.Offer("Three", tags: ["theme"]);
        _gallery.Offer("Four");
        await using var services = NewServices();
        var page = await LoadAsync(services);
        var topics = page.Topics.ToList();

        page.Topic = "theme";

        Assert.Equal(["", "theme"], topics);
        Assert.Equal("3 of 4 extensions", page.Status);
        Assert.DoesNotContain("Four", NamesIn(page));
    }

    [Fact]
    public async Task SearchKeepsTheChosenExtensionAndItsPicture()
    {
        _gallery.Offer("Blue Steel");
        _gallery.Offer("Rainbow Braces");
        await using var services = NewServices();
        var page = await LoadAsync(services);
        page.Selected = page.Rows.Single(row => row.Extension.Name == "Rainbow Braces");
        await page.Selected.LoadPictureCommand.ExecuteAsync(null);
        var picture = page.Selected.Picture;

        page.Query = "rain";

        Assert.NotNull(picture);
        Assert.Same(picture, page.Selected?.Picture);
        Assert.Equal(["Blue Steel", "Rainbow Braces"], _gallery.Asked);
    }

    [Fact]
    public async Task SearchForATagLooksThroughEverything()
    {
        _gallery.Offer("One", tags: ["theme"]);
        _gallery.Offer("Two", tags: ["theme"]);
        _gallery.Offer("Three", tags: ["theme", "dark"]);
        _gallery.Offer("Four", tags: ["dark"]);
        await using var services = NewServices();
        var page = await LoadAsync(services);
        page.Topic = "theme";

        page.SearchForCommand.Execute("dark");

        Assert.Equal(["Three", "Four"], NamesIn(page));
    }

    [Fact]
    public async Task FailedDownloadIsToldUntilAnotherExtensionShows()
    {
        _gallery.Offer("One");
        _gallery.Offer("Two");
        await using var services = NewServices();
        var page = await LoadAsync(services);

        await page.Details.Download.DownloadCommand.ExecuteAsync(page.Selected);
        var told = page.Details.Download.Status;
        page.Selected = page.Rows.Last();

        Assert.Equal("The gallery is closed.", told);
        Assert.Equal("", page.Details.Download.Status);
    }

    [Fact]
    public async Task RefreshMayBeginAgainWhileItRuns()
    {
        _gallery.Offer("One");
        await using var services = NewServices();
        var page = await LoadAsync(services);
        _gallery.Wait = token => Task.Delay(Timeout.Infinite, token);
        var first = page.RefreshCommand.ExecuteAsync(null);
        _gallery.Wait = _ => Task.CompletedTask;
        _gallery.Offer("Two");

        await page.RefreshCommand.ExecuteAsync(null);
        await first;

        Assert.Equal("2 extensions", page.Status);
    }

    [Fact]
    public async Task PackShownTwiceAsksTheGalleriesOnce()
    {
        _gallery.Offer("One");
        await using var services = NewServices();
        var companions = services.GetRequiredService<CompanionsViewModel>();
        var answer = new TaskCompletionSource();
        _gallery.Wait = _ => answer.Task;
        var pack = new InstalledExtension("Pack", "1.0", "Pack", "Somebody", "", _data.FullName);

        companions.Receive(new ShowCompanionsMessage(pack, []));
        companions.Receive(new ShowCompanionsMessage(pack, [new Companion("One", "The first")]));
        answer.SetResult();
        await (companions.LoadCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal(1, _gallery.Listings);
        Assert.True(Assert.Single(companions.Rows).CanDownload);
    }

    private static IEnumerable<string> NamesIn(GalleryViewModel page) => page.Rows.Select(row => row.Extension.Name);

    private static async Task<GalleryViewModel> LoadAsync(ServiceProvider services)
    {
        var page = services.GetRequiredService<GalleryViewModel>();
        await page.LoadCommand.ExecuteAsync(null);

        return page;
    }

    private ServiceProvider NewServices()
    {
        var services = new ServiceCollection().AddWpfStudio(new InlineDispatcher());
        services.Configure<StudioPaths>(paths => paths.DataDirectory = _data.FullName);
        services.AddSingleton<IGalleryCatalog>(_gallery);
        services.AddSingleton<IExtensionPictures>(new FakePictures());

        return services.BuildServiceProvider();
    }
}
