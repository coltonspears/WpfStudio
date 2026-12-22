using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core;

namespace WpfStudio.Shell.Tests;

public sealed class SymbolDirectorySettingsTests
{
    // Expanded with GetFullPath, as the list expands what it is given: a build agent's temporary folder is often in 8.3 short form.
    private static readonly string Root = Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())), "WpfStudio-SymbolFolders");
    private static string Folder(string name) => Path.Combine(Root, name);
    private static IEnumerable<(bool Up, bool Down)> Moves(SymbolPreferences symbols) => symbols.Directories.Select(entry => (entry.CanMoveUp, entry.CanMoveDown));

    [Fact]
    public async Task AChosenFolderJoinsTheEndOfTheListAndTheNextPickerOpensBesideIt()
    {
        var dialogs = new FakeDialogs();
        var symbols = new SymbolPreferences(dialogs);
        int changes = 0;
        symbols.Changed += () => changes++;
        Assert.False(symbols.HasDirectories);

        dialogs.Folders.Enqueue(Folder("Vendor") + Path.DirectorySeparatorChar);
        await symbols.AddCommand.ExecuteAsync(null);
        dialogs.Folders.Enqueue(Folder("Controls"));
        await symbols.AddCommand.ExecuteAsync(null);
        await symbols.AddCommand.ExecuteAsync(null); // Nothing queued: the picker was cancelled.

        Assert.Equal(new[] { Folder("Vendor"), Folder("Controls") }, symbols.Paths);
        Assert.True(symbols.HasDirectories);
        Assert.Equal(2, changes);
        Assert.Equal(new[] { null, Root, Root }, dialogs.FolderStarts);
        Assert.Equal("", symbols.Message);
    }

    [Fact]
    public void AFolderThatIsListedAlreadyOrCannotBeSearchedIsRefusedWithTheReason()
    {
        var symbols = new SymbolPreferences(new FakeDialogs());
        Assert.True(symbols.Add(Folder("Vendor")));
        int changes = 0;
        symbols.Changed += () => changes++;

        Assert.False(symbols.Add(Folder("VENDOR") + Path.DirectorySeparatorChar));
        Assert.Contains("already in the list", symbols.Message, StringComparison.Ordinal);
        Assert.False(symbols.Add(@"\\server\share\libs"));
        Assert.Contains("Network folders", symbols.Message, StringComparison.Ordinal);
        Assert.False(symbols.Add(@"libs\vendor"));
        Assert.Contains("full path", symbols.Message, StringComparison.Ordinal);
        Assert.Equal(0, changes);
        Assert.Equal(new[] { Folder("Vendor") }, symbols.Paths);

        Assert.True(symbols.Add(Folder("Controls")));
        Assert.Equal("", symbols.Message);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void NoMoreFoldersAreListedThanAreSearched()
    {
        var symbols = new SymbolPreferences(new FakeDialogs());
        for (int index = 0; index < SymbolDirectories.Maximum; index++) Assert.True(symbols.Add(Folder("Library" + index)));
        Assert.False(symbols.Add(Folder("OneMore")));
        Assert.Contains("Remove one first", symbols.Message, StringComparison.Ordinal);
        Assert.Equal(SymbolDirectories.Maximum, symbols.Directories.Count);
    }

    [Fact]
    public void MovingAndRemovingFoldersChangesTheSearchOrderAndWhichRowsCanMove()
    {
        var symbols = new SymbolPreferences(new FakeDialogs());
        symbols.Load(new() { Directories = [Folder("A"), Folder("B"), Folder("C")] });
        int changes = 0;
        symbols.Changed += () => changes++;
        Assert.Equal(new[] { (false, true), (true, true), (true, false) }, Moves(symbols));

        symbols.MoveUpCommand.Execute(symbols.Directories[0]);   // Already searched first.
        symbols.MoveDownCommand.Execute(symbols.Directories[2]); // Already searched last.
        Assert.Equal(0, changes);

        symbols.MoveDownCommand.Execute(symbols.Directories[0]);
        symbols.MoveUpCommand.Execute(symbols.Directories[2]);
        Assert.Equal(new[] { Folder("B"), Folder("C"), Folder("A") }, symbols.Paths);
        Assert.Equal(new[] { (false, true), (true, true), (true, false) }, Moves(symbols));

        symbols.RemoveCommand.Execute(symbols.Directories[1]);
        Assert.Equal(new[] { Folder("B"), Folder("A") }, symbols.Paths);
        Assert.Equal(new[] { (false, true), (true, false) }, Moves(symbols));
        Assert.Equal(3, changes);

        symbols.RemoveCommand.Execute(symbols.Directories[0]);
        Assert.Equal(new[] { (false, false) }, Moves(symbols));
        symbols.RemoveCommand.Execute(symbols.Directories[0]);
        Assert.False(symbols.HasDirectories);
    }

    [Fact]
    public async Task AFolderThatIsGoneStaysListedAndIsMarkedUntilItIsBack()
    {
        var root = Path.GetFullPath(Directory.CreateTempSubdirectory("WpfStudio-Symbols-").FullName);
        try
        {
            var symbols = new SymbolPreferences(new FakeDialogs());
            string gone = Path.Combine(root, "Gone");
            symbols.Load(new() { Directories = [root, gone] });
            await symbols.RefreshAsync();
            Assert.Equal(new[] { false, true }, symbols.Directories.Select(entry => entry.IsMissing));
            Assert.Equal(new[] { root, gone }, symbols.ToSettings().Directories);

            Directory.CreateDirectory(gone);
            await symbols.RefreshAsync();
            Assert.DoesNotContain(symbols.Directories, entry => entry.IsMissing);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task TheListSurvivesTheSettingsFileInSearchOrder()
    {
        var directory = Directory.CreateTempSubdirectory("WpfStudio-Symbols-").FullName;
        try
        {
            var symbols = new SymbolPreferences(new FakeDialogs());
            Assert.True(symbols.Add(Folder("Vendor")) && symbols.Add(Folder("Controls")));
            var store = new SettingsStore(directory);
            await store.SaveAsync(new StudioSettings { Symbols = symbols.ToSettings() });
            var restored = new SymbolPreferences(new FakeDialogs());
            restored.Load((await store.LoadAsync()).Symbols);
            Assert.Equal(new[] { Folder("Vendor"), Folder("Controls") }, restored.Paths);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void AListEditedByHandIsShownTheWayItIsSearched()
    {
        var symbols = new SymbolPreferences(new FakeDialogs()) { Message = "An earlier refusal." };
        symbols.Load(new() { Directories = [Folder("Vendor"), @"\\server\share", "relative", Folder("vendor") + @"\", Folder("Controls")] });
        Assert.Equal(new[] { Folder("Vendor"), Folder("Controls") }, symbols.Paths);
        Assert.Equal("", symbols.Message);
    }

    [Fact]
    public async Task TheShellRestoresTheListAndSavesAChange()
    {
        await using var test = new ShellTestContext();
        var store = new SettingsStore(Path.Combine(test.Root, "state"));
        await store.SaveAsync(new StudioSettings { Symbols = new() { Directories = [Folder("Vendor")] } });
        await test.Shell.InitializeAsync([]);
        Assert.Equal(new[] { Folder("Vendor") }, test.Shell.Symbols.Paths);

        test.Dialogs.Folders.Enqueue(Folder("Controls"));
        await test.Shell.Symbols.AddCommand.ExecuteAsync(null);
        await test.Shell.TryCloseAsync();
        Assert.Equal(new[] { Folder("Vendor"), Folder("Controls") }, (await store.LoadAsync()).Symbols.Directories);
    }

    [Fact]
    public async Task OpeningThePageLooksForTheFoldersAgain()
    {
        await using var test = new ShellTestContext();
        string gone = Path.Combine(test.Root, "Gone");
        test.Shell.Symbols.Load(new() { Directories = [test.Root, gone] });
        Assert.DoesNotContain(test.Shell.Symbols.Directories, entry => entry.IsMissing);

        await test.Shell.OpenSettingsCommand.ExecuteAsync(ShellViewModel.SymbolsPage);
        Assert.Equal(ShellViewModel.SymbolsPage, test.Shell.SettingsPage);
        await WaitUntilAsync(() => test.Shell.Symbols.Directories[1].IsMissing);
        Assert.False(test.Shell.Symbols.Directories[0].IsMissing);

        // The folder came back while another page was showing; returning to this one finds it.
        test.Shell.ShowSettingsPageCommand.Execute(ShellViewModel.AppearancePage);
        Directory.CreateDirectory(gone);
        test.Shell.ShowSettingsPageCommand.Execute(ShellViewModel.SymbolsPage);
        await WaitUntilAsync(() => !test.Shell.Symbols.Directories[1].IsMissing);
    }

    [Fact]
    public async Task TheCommandPaletteOpensThePage()
    {
        await using var test = new ShellTestContext();
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">symbol directories";
        test.Shell.Palette.Selected = Assert.Single(test.Shell.Palette.Results, entry => entry.Label == "Symbol directories settings");
        await test.Shell.Palette.ExecuteCommand.ExecuteAsync(null);
        Assert.True(test.Shell.IsSettingsOpen);
        Assert.Equal(ShellViewModel.SymbolsPage, test.Shell.SettingsPage);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(condition());
    }
}
