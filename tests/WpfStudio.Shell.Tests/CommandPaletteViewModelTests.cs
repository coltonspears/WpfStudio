using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

/// <summary>The command palette against a fake host, without a shell.</summary>
public sealed class CommandPaletteViewModelTests
{
    [Fact]
    public async Task CommandModeRanksByFuzzyScoreAndExecutesTheSelection()
    {
        var host = new Host();
        var ran = new List<string>();
        host.Commands = [Entry("Build", "Build", ran), Entry("Build", "Rebuild", ran), Entry("View", "Output", ran)];
        var palette = new CommandPaletteViewModel(host);

        palette.OpenCommands();
        Assert.True(palette.IsOpen);
        Assert.True(palette.IsCommandMode);
        Assert.Equal(3, palette.Results.Count);
        palette.Query = ">rbld";
        Assert.Equal("Rebuild", Assert.Single(palette.Results).Label);
        palette.Query = ">zzzz";
        Assert.Empty(palette.Results);

        palette.Query = ">bu";
        Assert.Equal("Build", palette.Results[0].Label);
        palette.NextCommand.Execute(null);
        Assert.Equal("Rebuild", palette.Selected?.Label);
        await palette.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal(["Rebuild"], ran);
        Assert.False(palette.IsOpen);
    }

    [Fact]
    public void FileModeListsOpenDocumentsFirstThenWorkspaceFilesByName()
    {
        var host = new Host
        {
            Files = [@"C:\Shop\Views\CustomerView.xaml", @"C:\Shop\ViewModels\CustomerViewModel.cs", @"C:\Shop\Program.cs"],
            OpenPaths = [@"C:\Shop\Program.cs"],
        };
        var palette = new CommandPaletteViewModel(host);
        palette.OpenFiles();
        Assert.False(palette.IsCommandMode);
        Assert.Equal("Program.cs", palette.Results[0].Label);
        palette.Query = "cvm";
        Assert.Equal("CustomerViewModel.cs", palette.Results[0].Label);
        palette.Query = ">";
        Assert.True(palette.IsCommandMode);
    }

    [Fact]
    public async Task SymbolModeQueriesTheHostAfterAPauseAndNavigatesOnExecute()
    {
        var host = new Host { Symbols = [new("Customer", "Shop.Models", "Class", new(@"C:\Shop\Customer.cs", 120, 8, 7, 14))] };
        var palette = new CommandPaletteViewModel(host);
        palette.OpenSymbols();
        Assert.Empty(palette.Results);
        // Nothing was looked for yet, so nothing failed to match.
        Assert.Equal("Type part of the name of a type or member", palette.EmptyText);
        palette.Query = "#cust";
        Assert.Equal("Searching…", palette.EmptyText);
        // The palette waits 150 ms for more typing on a thread-pool timer, which on a four-core runner starting every test class
        // at once ran later than the 400 ms this used to allow.
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            while (palette.Results.Count == 0) await Task.Delay(10, deadline.Token);
        var entry = Assert.Single(palette.Results);
        Assert.Equal("Customer", entry.Label);
        Assert.Contains("Customer.cs:7", entry.Detail);
        await palette.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal([(@"C:\Shop\Customer.cs", 7, 14)], host.Navigations);
    }

    [Fact]
    public async Task OutlineModeListsTheActiveFileInOrderAndOpensOnTheMemberAtTheCaret()
    {
        var host = new Host
        {
            Outline = new(@"C:\Shop\Cart.cs", 130,
            [
                new("Cart", "Class", null, null, 0, 400, 1, 7), new("Total(int rate)", "Method", "int", "Cart", 100, 180, 5, 9), new("Lines", "Property", "List<Line>", "Cart", 200, 240, 9, 23),
            ])
        };
        var palette = new CommandPaletteViewModel(host);
        palette.OpenOutline();
        Assert.Equal(PaletteMode.Outline, palette.Mode);
        Assert.Equal("File structure", palette.ModeLabel);
        Assert.Equal(["Cart", "Total(int rate)", "Lines"], palette.Results.Select(entry => entry.Label));
        Assert.Equal("Total(int rate)", palette.Selected?.Label);
        Assert.Equal("int · Cart", palette.Selected?.Detail);

        palette.Query = "@lin";
        Assert.Equal("Lines", palette.Selected?.Label);
        Assert.Equal(1, host.OutlineRequests); // Narrowing the list does not ask the worker again.
        await palette.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal([(@"C:\Shop\Cart.cs", 9, 23)], host.Navigations);

        // The next time it may be another file.
        host.Outline = null;
        palette.OpenOutline();
        Assert.Empty(palette.Results);
        Assert.Equal(2, host.OutlineRequests);
    }

    [Fact]
    public void RecentModeListsOnlyWhatWasUsedAndKeepsThatOrder()
    {
        var host = new Host { Files = [@"C:\Shop\Other.cs"], Recent = [@"C:\Shop\Zebra.cs", @"C:\Shop\Apple.xaml"] };
        var palette = new CommandPaletteViewModel(host);
        palette.OpenRecent();
        Assert.Equal(PaletteMode.Recent, palette.Mode);
        Assert.Equal(["Zebra.cs", "Apple.xaml"], palette.Results.Select(entry => entry.Label));
        palette.Query = "app";
        Assert.Equal("Apple.xaml", Assert.Single(palette.Results).Label);
        Assert.Equal(PaletteMode.Recent, palette.Mode);

        // Another mode's mark still works from here, and Go to file afterwards lists every file again.
        palette.Query = ">";
        Assert.True(palette.IsCommandMode);
        palette.OpenFiles();
        Assert.Equal(PaletteMode.Files, palette.Mode);
        Assert.Contains(palette.Results, entry => entry.Label == "Other.cs");
    }

    [Fact]
    public void FuzzyScoreFavoursPrefixesAndWordStarts()
    {
        Assert.Null(CommandPaletteViewModel.FuzzyScore("Build", "xyz"));
        Assert.NotNull(CommandPaletteViewModel.FuzzyScore("CounterViewModel.cs", "cvm"));
        Assert.True(CommandPaletteViewModel.FuzzyScore("Build", "bu") > CommandPaletteViewModel.FuzzyScore("Rebuild", "bu"));
        Assert.Equal(0, CommandPaletteViewModel.FuzzyScore("anything", ""));
    }

    private static PaletteEntry Entry(string category, string label, List<string> ran) =>
        new(label, "", () => { ran.Add(label); return Task.CompletedTask; }, category);

    private sealed class Host : ICommandPaletteHost
    {
        public void PaletteOpenChanged() { }
        public List<string> Files { get; set; } = [];
        public List<string> OpenPaths { get; set; } = [];
        public List<PaletteEntry> Commands { get; set; } = [];
        public List<SymbolSearchResult> Symbols { get; set; } = [];
        public List<(string Path, int Line, int Column)> Navigations { get; } = [];
        public event Action? DocumentsChanged;
        public void ChangeDocuments() => DocumentsChanged?.Invoke();
        public IEnumerable<PaletteEntry> CommandEntries() => Commands;
        public PaletteEntry FileEntry(string path) => new(Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", () => Task.CompletedTask, IconKind: "File");
        public string WorkspaceRoot => @"C:\Shop";
        public bool IsSymbolSearchAvailable => true;
        public Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolsAsync(string query, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<SymbolSearchResult>>(Symbols.Where(s => s.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray());
        public List<string> Recent { get; set; } = [];
        public IReadOnlyList<string> RecentFiles => Recent;
        public DocumentOutline? Outline { get; set; }
        public int OutlineRequests { get; private set; }
        public Task<DocumentOutline?> GetOutlineAsync(CancellationToken token) { OutlineRequests++; return Task.FromResult(Outline); }
        public string? WorkspacePath => @"C:\Shop\Shop.sln";
        public IReadOnlyList<string> WorkspaceFiles => Files;
        public IReadOnlyList<string> OpenDocumentPaths => OpenPaths;
        public IReadOnlyDictionary<string, string> OpenDocumentTexts() => new Dictionary<string, string>();
        public (string Path, int Line)? ActiveLocation => null;
        public string? SelectedExplorerFile => null;
        public IUserDialogService Dialogs => new FakeDialogs();
        public CancellationToken Lifetime => CancellationToken.None;
        public Task GuardAsync(Func<Task> action) => action();
        public void ReportStatus(string status) { }
        public Task NavigateAsync(string path, int line, int column) { Navigations.Add((path, line, column)); return Task.CompletedTask; }
        public Task OpenDocumentAsync(string path) => Task.CompletedTask;
        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);
    }
}
