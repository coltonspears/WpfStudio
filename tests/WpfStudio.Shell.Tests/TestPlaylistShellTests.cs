using WpfStudio.App.Features.Testing;
using WpfStudio.Workspace.Testing;
using static WpfStudio.Shell.Tests.TestRepeatShell;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Test playlists in the Tests pane: choosing one, adding tests to it, taking them out and making a new one. dotnet build and dotnet test
/// are replaced by <see cref="TestRepeatFakeRunner"/>, so no process starts.
/// </summary>
[Collection(TestRunCollection.Name)]
public sealed class TestPlaylistShellTests
{
    private const string Mixed = """
        <Playlist Version="2.0">
          <Rule Name="Includes" Match="Any">
            <Rule Match="All">
              <Property Name="Namespace" Value="Shop" />
              <Rule Match="Any">
                <Rule Match="All"><Property Name="Class" Value="OrderTests" /></Rule>
                <Rule Match="All"><Property Name="TestWithNormalizedFullyQualifiedName" Value="Shop.CartTests.Adds" /></Rule>
              </Rule>
            </Rule>
          </Rule>
        </Playlist>
        """;

    [Fact]
    public Task AChosenPlaylistNarrowsTheListItsCountsAndWhatRunAllRuns() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        await OpenAsync(test);
        await test.CreateFileAsync("Smoke.playlist", TestPlaylistFile.Create(["Shop.CartTests.Adds", "Shop.OrderTests.Ships", "Shop.GoneTests.Left"]));
        await RunAllOnceAsync(tests, (name, _) => name == "Shop.CartTests.Saves" ? TestOutcome.Failed : TestOutcome.Passed);
        Assert.Equal("1 failed · 2 passed", tests.Status);
        Assert.True(tests.RunFailedCommand.CanExecute(null));

        var smoke = await ChooseAsync(tests, "Smoke");
        Assert.Equal(["All tests", "Smoke", "Open a playlist file…"], tests.PlaylistChoices.Select(choice => choice.Label));
        // Only its tests are listed and counted. The test that failed is not one of them.
        Assert.Equal(["CartTests.Adds", "OrderTests.Ships"], Shown(tests));
        Assert.Equal("Smoke: 2 passed", tests.Status);
        Assert.False(tests.RunFailedCommand.CanExecute(null));
        // Without the language service only the tests that ran are known, so none of its tests is called missing.
        Assert.False(tests.HasMissingTests);
        Assert.False(tests.HasPlaylistNote);

        // Run all runs only its tests.
        var runner = new TestRepeatFakeRunner(TestRepeatShell.Tests);
        using (runner.Substitute()) await tests.RunAllCommand.ExecuteAsync(null);
        Assert.Equal(["Shop.CartTests.Adds", "Shop.OrderTests.Ships"], Assert.Single(runner.Asked));
        Assert.Equal("2 tests passed", shell.Status);

        // The filter narrows it further.
        tests.Filter = "ships";
        Assert.Equal(["OrderTests.Ships"], Shown(tests));
        tests.ClearFilterCommand.Execute(null);
        Assert.Equal(["CartTests.Adds", "OrderTests.Ships"], Shown(tests));

        // Open a playlist file… asks for one; when none is chosen, the list keeps what it showed.
        tests.SelectedPlaylist = TestPlaylistChoice.Open;
        await WaitForAsync(() => ReferenceEquals(tests.SelectedPlaylist, smoke));
        Assert.Equal("Smoke: 2 passed", tests.Status);

        // All tests lists and counts every test again.
        tests.SelectedPlaylist = TestPlaylistChoice.All;
        Assert.False(tests.IsPlaylistShown);
        Assert.Equal(["CartTests.Adds", "CartTests.Saves", "OrderTests.Ships"], Shown(tests));
        Assert.Equal("1 failed · 2 passed", tests.Status);
        Assert.True(tests.RunFailedCommand.CanExecute(null));
    });

    [Fact]
    public Task TestsAreAddedToAPlaylistTakenOutOfItAndMadeIntoANewOne() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        await OpenAsync(test);
        var smoke = await test.CreateFileAsync("Smoke.playlist", TestPlaylistFile.Create(["Shop.CartTests.Adds"]));
        await RunAllOnceAsync(tests);
        tests.IsShown = true;
        await WaitForAsync(() => tests.PlaylistMenu.Any(entry => entry.Label == "Smoke"));
        Assert.Equal(["Smoke", "New playlist…"], tests.PlaylistMenu.Select(entry => entry.Label));

        // Add to playlist ▸ Smoke, once.
        tests.SelectedRow = Row(tests, "Saves");
        await tests.AddToPlaylistCommand.ExecuteAsync(tests.PlaylistMenu[0]);
        Assert.Equal("1 test added to Smoke", shell.Status);
        Assert.Equal(["Shop.CartTests.Adds", "Shop.CartTests.Saves"], await NamesInAsync(smoke));
        await tests.AddToPlaylistCommand.ExecuteAsync(tests.PlaylistMenu[0]);
        Assert.Equal("Smoke has Saves already", shell.Status);
        Assert.Equal(["Shop.CartTests.Adds", "Shop.CartTests.Saves"], await NamesInAsync(smoke));

        // While it is shown, Remove from playlist takes a test out, and the list follows.
        await ChooseAsync(tests, "Smoke");
        Assert.Equal(["CartTests.Adds", "CartTests.Saves"], Shown(tests));
        Assert.True(tests.IsPlaylistShown);
        await tests.RemoveFromPlaylistCommand.ExecuteAsync(Row(tests, "Adds"));
        Assert.Equal("1 test taken out of Smoke", shell.Status);
        Assert.Equal(["Shop.CartTests.Saves"], await NamesInAsync(smoke));
        Assert.Equal(["CartTests.Saves"], Shown(tests));
        Assert.Equal("Smoke: 1 passed", tests.Status);

        // New playlist… starts with the selected class's tests, checks the name as it is typed and saves it beside the solution.
        tests.SelectedPlaylist = TestPlaylistChoice.All;
        tests.SelectedRow = Class(tests, "OrderTests");
        tests.NewPlaylistCommand.Execute(null);
        var form = Assert.IsType<TestPlaylistFormViewModel>(tests.PlaylistForm);
        Assert.True(tests.IsPlaylistPanelShown);
        Assert.Equal(["Shop.OrderTests.Ships"], form.Tests);
        Assert.Equal("Type a name for the playlist.", form.Problem);
        form.Name = "smoke";
        Assert.Equal("There is a playlist named smoke already.", form.Problem);
        Assert.False(form.CreateCommand.CanExecute(null));
        form.Name = "Orders";
        Assert.Null(form.Problem);
        await form.CreateCommand.ExecuteAsync(null);

        Assert.Null(tests.PlaylistForm);
        Assert.False(tests.IsPlaylistPanelShown);
        Assert.Equal(TestPlaylistFile.Create(["Shop.OrderTests.Ships"]), await File.ReadAllTextAsync(Path.Combine(test.Root, "Orders.playlist")));
        Assert.StartsWith("Orders.playlist saved beside the solution with 1 test.", shell.Status, StringComparison.Ordinal);
        Assert.Equal(["Orders", "Smoke", "New playlist…"], tests.PlaylistMenu.Select(entry => entry.Label));
        await ChooseAsync(tests, "Orders");
        Assert.Equal(["OrderTests.Ships"], Shown(tests));
    });

    [Fact]
    public Task WhatAPlaylistSaysThatIsNotReadHereIsNotedAndTheFileIsLeftAsItIs() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        await OpenAsync(test);
        // Found in a folder below the solution's.
        var mixed = await test.CreateFileAsync(Path.Combine("Lists", "Mixed.playlist"), Mixed);
        await RunAllOnceAsync(tests);

        await ChooseAsync(tests, "Mixed");
        Assert.Equal(["CartTests.Adds"], Shown(tests));
        Assert.True(tests.HasPlaylistNote);
        Assert.Contains("so the list leaves out every test of the class Shop.OrderTests.", tests.PlaylistNote, StringComparison.Ordinal);
        Assert.Contains("Change those rules in Visual Studio.", tests.PlaylistNote, StringComparison.Ordinal);
        Assert.True(tests.IsPlaylistPanelShown);

        // Changing it here would lose those rules, so it is not changed.
        tests.SelectedRow = Row(tests, "Saves");
        await tests.AddToPlaylistCommand.ExecuteAsync(tests.PlaylistMenu.Single(entry => entry.Label == "Mixed"));
        Assert.EndsWith("change it in Visual Studio, or make a new playlist.", shell.Status, StringComparison.Ordinal);
        Assert.Equal(Mixed, await File.ReadAllTextAsync(mixed));

        // Closed, the note stays closed for this playlist.
        tests.ClosePlaylistNoteCommand.Execute(null);
        Assert.False(tests.HasPlaylistNote);
        Assert.False(tests.IsPlaylistPanelShown);
        tests.Filter = "adds";
        Assert.False(tests.HasPlaylistNote);
    });

    /// <summary>Opens the Playlist list unless the playlist is listed already, waits for it to be found and chooses it.</summary>
    private static async Task<TestPlaylistChoice> ChooseAsync(TestsViewModel tests, string name)
    {
        tests.IsShown = true;
        // Opening the list looks again; only when it is needed, so that no search is left going after this.
        if (!tests.PlaylistChoices.Any(choice => choice.Label == name)) tests.IsPlaylistPickerOpen = true;
        await WaitForAsync(() => tests.PlaylistChoices.Any(choice => choice.Label == name));
        tests.IsPlaylistPickerOpen = false;
        var choice = tests.PlaylistChoices.Single(choice => choice.Label == name);
        tests.SelectedPlaylist = choice;
        await WaitForAsync(() => tests.IsPlaylistShown && tests.Status.StartsWith(name, StringComparison.Ordinal));
        return choice;
    }

    private static async Task<string[]> NamesInAsync(string path) => [.. TestPlaylistFile.Parse(path, await File.ReadAllTextAsync(path)).Tests.Select(one => one.Name)];
}
