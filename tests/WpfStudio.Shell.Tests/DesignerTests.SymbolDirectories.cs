using WpfStudio.App.Features.Designer;
using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

public sealed partial class DesignerTests
{
    private static string Library(string name) => Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())), "WpfStudio-DesignerSymbols", name);

    [Fact]
    public async Task ARenderCarriesTheSymbolDirectoriesInSearchOrder()
    {
        var client = new FakePreview();
        var symbols = new SymbolPreferences(new FakeDialogs());
        symbols.Load(new() { Directories = [Library("Vendor"), Library("Controls")] });
        await using var model = new DesignerViewModel(client, new InlineDispatcher(), symbols: symbols) { AutoRefresh = false };
        await model.OpenAsync(Document("view.xaml"));
        Assert.Equal(new[] { Library("Vendor"), Library("Controls") }, client.Requests[^1].SymbolDirectories);

        symbols.MoveUpCommand.Execute(symbols.Directories[1]);
        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(new[] { Library("Controls"), Library("Vendor") }, client.Requests[^1].SymbolDirectories);
    }

    [Fact]
    public async Task ChangingTheSymbolDirectoriesMarksAPausedPreviewStaleUntilItIsRefreshed()
    {
        var client = new FakePreview();
        var symbols = new SymbolPreferences(new FakeDialogs());
        await using var model = new DesignerViewModel(client, new InlineDispatcher(), symbols: symbols) { AutoRefresh = false };
        await model.OpenAsync(Document("view.xaml"));
        Assert.True(model.IsCurrent);
        Assert.Empty(client.Requests[^1].SymbolDirectories!);

        Assert.True(symbols.Add(Library("Vendor")));
        Assert.False(model.IsCurrent);
        Assert.Equal("Symbol directories changed. Refresh to apply them.", model.Status);
        Assert.Single(client.Requests);

        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(new[] { Library("Vendor") }, client.Requests[^1].SymbolDirectories);
        Assert.True(model.IsCurrent);
    }

    [Fact]
    public async Task ChangingTheSymbolDirectoriesRendersALivePreviewAgain()
    {
        var client = new FakePreview();
        var again = new TaskCompletionSource<PreviewRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Render = request =>
        {
            if (client.Requests.Count == 2) again.TrySetResult(request);
            return Task.FromResult(Snapshot(request.Version));
        };
        var symbols = new SymbolPreferences(new FakeDialogs());
        await using var model = new DesignerViewModel(client, new InlineDispatcher(), symbols: symbols);
        await model.OpenAsync(Document("view.xaml"));

        Assert.True(symbols.Add(Library("Vendor")));
        var request = await again.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(new[] { Library("Vendor") }, request.SymbolDirectories);
    }

    [Fact]
    public async Task AClosedDesignerStopsFollowingTheSymbolDirectories()
    {
        var client = new FakePreview();
        var symbols = new SymbolPreferences(new FakeDialogs());
        var model = new DesignerViewModel(client, new InlineDispatcher(), symbols: symbols);
        await model.OpenAsync(Document("view.xaml"));
        await model.DisposeAsync();
        string closed = model.Status;

        Assert.True(symbols.Add(Library("Vendor")));
        Assert.Equal(closed, model.Status);
        Assert.Single(client.Requests);
    }

    [Fact]
    public async Task TheShellsDesignerSearchesTheFoldersListedInSettings()
    {
        var client = new FakePreview();
        await using var context = new ShellTestContext(client);
        var path = await context.CreateFileAsync("View.xaml", BoundSource);
        await context.Shell.OpenDocumentAsync(path);
        context.Shell.Designer.AutoRefresh = false;
        Assert.True(context.Shell.Symbols.Add(Library("Vendor")));
        await context.Shell.Designer.OpenAsync(context.Shell.ActiveDocument!.State);
        Assert.Equal(new[] { Library("Vendor") }, client.Requests[^1].SymbolDirectories);
    }
}
