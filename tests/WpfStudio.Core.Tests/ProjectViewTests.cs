using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

/// <summary>Which projects a saved view shows, pins and leaves out.</summary>
public sealed class ProjectViewTests
{
    private const string App = @"C:\Shop\App\App.csproj", Core = @"C:\Shop\Core\Core.csproj", Tools = @"C:\Shop\Tools\Tools.csproj";
    private static readonly string[] All = [App, Core, Tools];

    private static string[] Shown(ProjectView view) => [.. All.Where(view.IsShown)];

    [Fact]
    public void EverythingIsShownUntilSomethingIsHidden()
    {
        var view = ProjectView.Everything;
        Assert.Equal(All, Shown(view));
        Assert.False(view.Narrows(All));

        view = view.Show(Core.ToUpperInvariant(), false, All);

        Assert.Equal([App, Tools], Shown(view));
        Assert.True(view.Narrows(All));
        // A project added to the solution later is not left out by a view that only hides some.
        Assert.True(view.IsShown(@"C:\Shop\New\New.csproj"));
        Assert.Equal(All, Shown(view.Show(Core, true, All)));
    }

    [Fact]
    public void AFocusedViewGrowsAndShrinksOneProjectAtATime()
    {
        var view = ProjectView.Everything.FocusOn([App]);
        Assert.Equal([App], Shown(view));
        Assert.False(view.IsShown(@"C:\Shop\New\New.csproj"));

        view = view.Show(Tools, true, All);
        Assert.Equal([App, Tools], Shown(view));
        Assert.Equal([Tools], Shown(view.Show(App, false, All)));
        Assert.Equal(All, Shown(view.ShowAll()));
    }

    [Fact]
    public void OnlyPinnedShowsThePinnedAndLeavesThatWhenTheLastIsUnpinned()
    {
        Assert.False(ProjectView.Everything.ShowOnlyPinned(true).OnlyPinned);

        var view = ProjectView.Everything.Pin(App).Pin(Core).Pin(App.ToLowerInvariant()).ShowOnlyPinned(true);
        Assert.Equal([App, Core], view.Pinned);
        Assert.Equal([App, Core], Shown(view));

        // Showing one more while only pinned ones are listed does not pin it.
        var more = view.Show(Tools, true, All);
        Assert.Equal(All, Shown(more));
        Assert.False(more.IsPinned(Tools));

        view = view.Unpin(App);
        Assert.Equal([Core], Shown(view));
        view = view.Unpin(Core);
        Assert.False(view.OnlyPinned);
        Assert.Equal(All, Shown(view));
    }

    [Fact]
    public void AViewOfProjectsThatAreGoneShowsWhatThereIs()
    {
        var view = ProjectView.Everything.Pin(App).FocusOn([@"C:\Shop\Gone\Gone.csproj"]);
        Assert.Empty(Shown(view));

        var usable = view.For(All);

        Assert.Equal(All, Shown(usable));
        Assert.True(usable.IsPinned(App));
        // It applies again once the project is back, such as after a switch to the branch that has it.
        Assert.Same(view, view.For([@"C:\Shop\Gone\Gone.csproj", App]));
    }

    [Fact]
    public async Task AViewSurvivesBeingSavedAndADamagedOneIsEverything()
    {
        var folder = Directory.CreateTempSubdirectory("wpfstudio-project-view");
        try
        {
            var store = new WorkspaceStateStore<ProjectView>("project-view", folder.FullName);
            await store.SaveAsync(@"C:\Shop\Shop.sln", [ProjectView.Everything.Pin(App).Show(Tools, false, All)]);

            var read = Assert.Single(await store.LoadAsync(@"C:\Shop\Shop.sln"));
            Assert.Equal([App], read.Pinned);
            Assert.Equal([App, Core], Shown(read));

            var file = Assert.Single(folder.GetFiles("*.json", SearchOption.AllDirectories));
            await File.WriteAllTextAsync(file.FullName, """[{ "Pinned": null, "Hidden": null, "Focused": null }]""");
            Assert.Equal(All, Shown(Assert.Single(await store.LoadAsync(@"C:\Shop\Shop.sln"))));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
