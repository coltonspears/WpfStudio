using WpfStudio.App.Views;

namespace WpfStudio.Shell.Tests;

public sealed class SettingsSearchTests
{
    private static readonly SettingsSearchResult[] Entries =
    [
        new("Text editor", "", "Editor", "Text editor", null),
        new("Tab size", "The width of a tab and of one indentation level.", "Editor", "Text editor", null),
        new("Reopen tabs when a solution opens", "Brings back the tabs the solution had last time.", "Files", "Files and saving", null),
        new("Start programs", "Start the startup project under the debugger.", "McpAccess", "Permissions", null),
    ];

    [Fact]
    public void ANameWithTheWordsComesBeforeADescriptionWithThem()
    {
        var search = new SettingsSearch(() => Entries) { Query = "solution tabs" };
        Assert.True(search.IsSearching);
        Assert.Equal("Reopen tabs when a solution opens", Assert.Single(search.Results).Name);

        search.Query = "tab";
        Assert.Equal(["Tab size", "Reopen tabs when a solution opens"], search.Results.Select(result => result.Name));
        search.Query = "permissions programs";
        Assert.Equal("Start programs", Assert.Single(search.Results).Name);
        search.Query = "zebra";
        Assert.Empty(search.Results);
        Assert.Null(search.Selected);
        search.Query = " ";
        Assert.False(search.IsSearching);
    }

    [Fact]
    public void ArrowsMoveTheSelectionAndEnterChoosesIt()
    {
        var read = 0;
        var search = new SettingsSearch(() =>
        {
            read++;
            return Entries;
        });
        var chosen = new List<SettingsSearchResult>();
        search.Chosen += chosen.Add;
        search.OpenCommand.Execute(null);
        Assert.Empty(chosen);

        search.Query = "tab";
        search.NextCommand.Execute(null);
        search.NextCommand.Execute(null);
        search.OpenCommand.Execute(null);
        search.PreviousCommand.Execute(null);
        search.OpenCommand.Execute(null);
        Assert.Equal(["Files", "Editor"], chosen.Select(result => result.Page));
        Assert.Equal(1, read);
    }
}
