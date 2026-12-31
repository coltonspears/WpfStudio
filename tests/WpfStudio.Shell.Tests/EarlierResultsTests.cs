using WpfStudio.App.ViewModels;

namespace WpfStudio.Shell.Tests;

/// <summary>The lists the Search pane showed before the one it shows.</summary>
public sealed class EarlierResultsTests
{
    [Fact]
    public async Task ASearchCanBeShownAgainAndReplacedInAfterAnother()
    {
        await using var test = new ShellTestContext();
        var shell = test.Shell;
        shell.Workspace = new(Path.Combine(test.Root, "Shop.sln"), "Test", [], []);
        await shell.OpenDocumentAsync(await test.CreateFileAsync("Prices.cs", "class Prices\n{\n    int first;\n    int second;\n}\n"));
        shell.SearchScope = SearchScope.OpenFiles;
        Assert.False(shell.ShowEarlierResultsCommand.CanExecute(null));

        await SearchAsync("first");
        Assert.False(shell.HasEarlierResults);
        await SearchAsync("int");
        await SearchAsync("nowhere");
        // One that found nothing is not worth going back to.
        await SearchAsync("second");
        Assert.Equal(["2 matches for “int” in 1 file", "1 match for “first” in 1 file"], shell.EarlierResults.Select(earlier => earlier.Title));

        shell.ShowEarlierResultsCommand.Execute(shell.EarlierResults[1]);
        Assert.Equal("int first;", Assert.Single(shell.SearchResults).Text);
        Assert.Equal("1 match for “first” in 1 file", shell.SearchResultsTitle);
        Assert.True(shell.IsTextSearchShown);
        Assert.True(shell.ReplaceAllCommand.CanExecute(null));
        Assert.Equal(["1 match for “second” in 1 file", "2 matches for “int” in 1 file"], shell.EarlierResults.Select(earlier => earlier.Title));

        // The same search again is one entry, and without a choice the command goes back and forth between two.
        await SearchAsync("int");
        Assert.Equal(["1 match for “first” in 1 file", "1 match for “second” in 1 file", "2 matches for “int” in 1 file"], shell.EarlierResults.Select(earlier => earlier.Title));
        shell.ShowEarlierResultsCommand.Execute(null);
        Assert.Equal("1 match for “first” in 1 file", shell.SearchResultsTitle);
        shell.ShowEarlierResultsCommand.Execute(null);
        Assert.Equal("2 matches for “int” in 1 file", shell.SearchResultsTitle);
        Assert.Equal(2, shell.EarlierResults.Count);

        ((IWorkspaceLifecycleHost)shell).ClearHistory();
        Assert.False(shell.HasEarlierResults);

        async Task SearchAsync(string query)
        {
            shell.SearchQuery = query;
            await shell.SearchCommand.ExecuteAsync(null);
        }
    }
}
