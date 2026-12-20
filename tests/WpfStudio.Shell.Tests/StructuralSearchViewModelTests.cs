using WpfStudio.App.Features.StructuralSearch;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The structural search overlay against a fake host: the placeholder table as a pattern is typed (read by a real engine, which
/// needs no solution for that), grouped results, the replace through the change review, and saved searches.
/// </summary>
public sealed class StructuralSearchViewModelTests : IDisposable
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "WpfStudio-StructuralSearch-" + Guid.NewGuid().ToString("N"));
    private static readonly string App = Path.Combine(Folder, "App", "App.csproj");
    private static readonly string Lib = Path.Combine(Folder, "Lib", "Lib.csproj");
    private static readonly string First = Path.Combine(Folder, "App", "First.cs");
    private static readonly string Second = Path.Combine(Folder, "Lib", "Second.cs");

    private sealed class Host : IStructuralSearchHost, IDisposable
    {
        private readonly WorkspaceEngine _engine = new();
        private readonly WorkspaceStateStore<StructuralSearchSavedSearch> _store = new("structural-searches", Path.Combine(Folder, "state"));

        public WorkspaceSnapshot? Workspace { get; set; } = new(Path.Combine(Folder, "Shop.sln"), "10.0",
            [new("1", "App", App, "net10.0", null, true, [new(First, "First.cs", "Compile")]), new("2", "Lib", Lib, "net10.0", null, false, [new(Second, "Second.cs", "Compile")])], []);

        public CancellationToken Lifetime => CancellationToken.None;
        public bool IsLanguageServiceConnected { get; set; } = true;
        public string? ActiveCSharpPath { get; set; }
        public string? ActiveProjectPath { get; set; }
        public List<StructuralSearchRequest> Requests = [];
        /// <summary>What a search answers, by project; the reading of the pattern comes from the real engine.</summary>
        public Dictionary<string, IReadOnlyList<StructuralSearchMatch>> Matches = new(StringComparer.OrdinalIgnoreCase);
        public int ExtraTotal;

        public async Task<StructuralSearchResult> FindStructuralAsync(StructuralSearchRequest request, CancellationToken token)
        {
            Requests.Add(request);
            var analysis = (await _engine.FindStructuralAsync(request with { AnalyzeOnly = true }, token)).Analysis;
            if (request.AnalyzeOnly) return new(request.Generation, analysis, [], 0, false, 0, 0);
            var found = Matches.TryGetValue(request.ProjectPath ?? request.Path ?? "", out var matches) ? matches : [];
            int total = found.Count + ExtraTotal;
            return new(request.Generation, analysis, [.. found.Take(request.Limit)], total, total > request.Limit, 3, 1);
        }

        public StructuralSearchReplaceRequest? Replace;
        public StructuralSearchReplaceResult ReplaceResult = new(new([new(First, 0, [new(10, 9, "a is null")], "HASH")], []), 1);

        public Task<StructuralSearchReplaceResult> ReplaceStructuralAsync(StructuralSearchReplaceRequest request, CancellationToken token)
        {
            Replace = request;
            return Task.FromResult(ReplaceResult);
        }

        public int Synchronized;

        public Task<string?> SynchronizeAsync(CancellationToken token)
        {
            Synchronized++;
            return Task.FromResult<string?>(null);
        }

        public (string Title, WorkspaceEditResult Edit)? Reviewed;
        public bool Accept;
        /// <summary>Whether anything was applied; a fake review applies nothing until it is accepted.</summary>
        public bool Applied;

        public Task<bool> ReviewAndApplyAsync(string title, WorkspaceEditResult edit)
        {
            Reviewed = (title, edit);
            Applied = Accept;
            return Task.FromResult(Accept);
        }

        public (string Path, int Line, int Column)? Navigated;

        public Task NavigateAsync(string path, int line, int column)
        {
            Navigated = (path, line, column);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<StructuralSearchSavedSearch>> LoadSearchesAsync(string workspacePath, CancellationToken token) => _store.LoadAsync(workspacePath, token);
        public Task SaveSearchesAsync(string workspacePath, IReadOnlyList<StructuralSearchSavedSearch> searches, CancellationToken token) => _store.SaveAsync(workspacePath, searches, token);
        public string Status = "";
        public void ShowStatus(string status) => Status = status;
        public int OverlayChanges;
        public void StructuralSearchOverlayChanged() => OverlayChanges++;
        public void Dispose() => _engine.Dispose();
    }

    private readonly Host _host = new();

    public void Dispose()
    {
        _host.Dispose();
        if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
    }

    private StructuralSearchViewModel Create() => new(_host) { AnalysisDelay = TimeSpan.Zero };

    private static StructuralSearchMatch Match(string path, int start, int line, string text, string project) =>
        new(path, start, text.Length, line, 9, text, [new("x", text[..1])], $"0:{start}", "HASH-" + Path.GetFileName(path), project);

    private static async Task TypeAsync(StructuralSearchViewModel search, string pattern, string? replacement = null)
    {
        search.Pattern = pattern;
        if (replacement is not null) search.Replacement = replacement;
        await search.Analysis;
    }

    [Fact]
    public async Task TypingAPatternFillsThePlaceholderTableWithWhatCanStandThere()
    {
        var search = Create();
        await TypeAsync(search, "async void $m$($args$) { $body$ }");
        Assert.Equal("Read as a member declaration.", search.PatternStatus);
        Assert.False(search.PatternFailed);
        Assert.Equal(["m", "args", "body"], search.Placeholders.Select(row => row.Name));
        Assert.Equal(StructuralSearchPlaceholderKind.Identifier, search.Placeholders[0].Kind!.Kind);
        Assert.False(search.Placeholders[0].HasChoice);
        Assert.Equal(StructuralSearchPlaceholderKind.Arguments, search.Placeholders[1].Kind!.Kind);
        Assert.Equal(StructuralSearchPlaceholderKind.Statements, search.Placeholders[2].Kind!.Kind);

        await TypeAsync(search, "$x$ == null");
        Assert.Equal("Read as an expression.", search.PatternStatus);
        var x = Assert.Single(search.Placeholders);
        Assert.True(x.HasChoice);
        Assert.True(x.IsExpression);
    }

    [Fact]
    public async Task AnUnreadablePatternSaysWhereAndKeepsTheTable()
    {
        var search = Create();
        await TypeAsync(search, "$x$ == null");
        await TypeAsync(search, "$x$ ==");
        Assert.True(search.PatternFailed);
        Assert.Contains("line 1, column 7", search.PatternStatus, StringComparison.Ordinal);
        Assert.Single(search.Placeholders);
    }

    [Fact]
    public async Task ChoosingAnotherKindIsSentWithTheNextReading()
    {
        var search = Create();
        await TypeAsync(search, "Log($first$, $rest$)");
        var rest = search.Placeholders.Single(row => row.Name == "rest");
        Assert.Equal(StructuralSearchPlaceholderKind.Expression, rest.Kind!.Kind);
        rest.Kind = rest.Kinds.Single(choice => choice.Kind == StructuralSearchPlaceholderKind.Arguments);
        await search.Analysis;
        Assert.Equal(StructuralSearchPlaceholderKind.Arguments, search.Placeholders.Single(row => row.Name == "rest").Kind!.Kind);
        Assert.Contains(_host.Requests.Last().Placeholders!, item => item.Name == "rest" && item.Kind == StructuralSearchPlaceholderKind.Arguments);
    }

    [Fact]
    public async Task TheTextRuleIsCheckedAsTypedAndATypeRuleIsCheckedByTheWorker()
    {
        var search = Create();
        await TypeAsync(search, "$x$.Result");
        var x = Assert.Single(search.Placeholders);
        x.TextPattern = "([";
        Assert.NotNull(x.TextPatternError);
        x.TextPattern = "^task";
        Assert.Null(x.TextPatternError);
        x.TypeName = "System.Threading.Tasks.Task";
        await search.Analysis;
        Assert.Contains(_host.Requests.Last().Placeholders!, item => item.Name == "x" && item.TypeName == "System.Threading.Tasks.Task" && item.TextPattern == "^task");
    }

    [Fact]
    public async Task AReplacementThatWouldNotParseIsShownAndReplaceIsOff()
    {
        var search = Create();
        await TypeAsync(search, "$x$ == null", "$y$ is null");
        Assert.Contains("$y$", search.ReplacementError, StringComparison.Ordinal);
        Assert.False(search.ReplaceAllCommand.CanExecute(null));
        await TypeAsync(search, "$x$ == null", "$x$ is null");
        Assert.Null(search.ReplacementError);
        Assert.True(search.Placeholders.Single().InReplacement);
        Assert.True(search.ReplaceAllCommand.CanExecute(null));
    }

    [Fact]
    public async Task AnExampleFillsTheBoxesAndItsConstraint()
    {
        var search = Create();
        search.Example = StructuralSearchViewModel.Examples.Single(example => example.Pattern == "$x$.Result");
        await search.Analysis;
        Assert.Equal("$x$.Result", search.Pattern);
        Assert.Equal("", search.Replacement);
        // The constraint arrives with the row, and the worker is asked again with it.
        await search.Analysis;
        Assert.Equal("System.Threading.Tasks.Task", search.Placeholders.Single().TypeName);
        Assert.Equal(10, StructuralSearchViewModel.Examples.Count);
    }

    [Fact]
    public async Task FindSearchesEachProjectAndListsTheMatchesByFile()
    {
        _host.Matches[App] = [Match(First, 10, 2, "a == null", "App"), Match(First, 40, 5, "b == null", "App")];
        _host.Matches[Lib] = [Match(Second, 12, 3, "c == null", "Lib")];
        var search = Create();
        await TypeAsync(search, "$x$ == null");
        await search.FindCommand.ExecuteAsync(null);
        Assert.Equal(1, _host.Synchronized);
        Assert.Equal([App, Lib], _host.Requests.Where(request => !request.AnalyzeOnly).Select(request => request.ProjectPath));
        Assert.Equal([First, First, Second], search.Results.Select(row => row.Path));
        Assert.Equal(3, search.Total);
        Assert.StartsWith("3 matches in 2 files", search.Summary, StringComparison.Ordinal);
        Assert.Equal("$x$ = a", search.Results[0].Bindings);
        Assert.Equal("App", search.Results[0].Folder);
        Assert.False(search.IsSearching);
    }

    [Fact]
    public async Task MoreThanTheLimitIsCountedAndTheLineSaysOnlyTheFirstAreListed()
    {
        _host.Matches[App] = [.. Enumerable.Range(0, StructuralSearchViewModel.ResultLimit + 10).Select(index => Match(First, index * 20, index + 1, "a == null", "App"))];
        _host.ExtraTotal = 490;
        var search = Create();
        search.Scope = StructuralSearchViewModel.Scopes.Single(scope => scope.Scope == StructuralSearchScope.CurrentProject);
        _host.ActiveProjectPath = App;
        await TypeAsync(search, "$x$ == null");
        await search.FindCommand.ExecuteAsync(null);
        Assert.Equal(StructuralSearchViewModel.ResultLimit, search.Results.Count);
        Assert.Contains($"first {2000:N0} of {2500:N0} matches", search.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCurrentFileScopeNeedsACSharpFileInFront()
    {
        var search = Create();
        search.Scope = StructuralSearchViewModel.Scopes.Single(scope => scope.Scope == StructuralSearchScope.CurrentFile);
        await TypeAsync(search, "$x$ == null");
        await search.FindCommand.ExecuteAsync(null);
        Assert.Contains("Open a C# file", search.Summary, StringComparison.Ordinal);
        _host.ActiveCSharpPath = First;
        await search.FindCommand.ExecuteAsync(null);
        Assert.Equal(First, _host.Requests.Last().Path);
    }

    [Fact]
    public async Task OpeningAMatchClosesTheOverlayAndKeepsTheResultsForNextTime()
    {
        _host.Matches[App] = [Match(First, 10, 2, "a == null", "App")];
        var search = Create();
        await search.OpenCommand.ExecuteAsync(null);
        Assert.True(search.IsOpen);
        await TypeAsync(search, "$x$ == null");
        await search.FindCommand.ExecuteAsync(null);
        await search.OpenResultCommand.ExecuteAsync(search.Results[0]);
        Assert.False(search.IsOpen);
        Assert.Equal((First, 2, 9), _host.Navigated);
        await search.OpenCommand.ExecuteAsync(null);
        Assert.Single(search.Results);
        Assert.True(_host.OverlayChanges >= 3);
    }

    [Fact]
    public async Task ReplaceSelectedSendsTheChosenMatchesAndWritesNothingBeforeTheReviewIsApplied()
    {
        _host.Matches[App] = [Match(First, 10, 2, "a == null", "App"), Match(First, 40, 5, "b == null", "App")];
        var search = Create();
        await TypeAsync(search, "$x$ == null", "$x$ is null");
        await search.FindCommand.ExecuteAsync(null);
        _host.Accept = false;
        await search.ReplaceSelectedCommand.ExecuteAsync(new List<object> { search.Results[1] });
        var target = Assert.Single(_host.Replace!.Targets!);
        Assert.Equal(First, target.Path);
        Assert.Equal("HASH-First.cs", target.FileHash);
        Assert.Equal(["0:40"], target.Keys);
        Assert.Equal("$x$ is null", _host.Replace.Search.Replacement);
        Assert.Equal("Structural replace: 1 match in 1 file", _host.Reviewed!.Value.Title);
        Assert.False(_host.Applied);
        // Declined: the list stays as it was.
        Assert.Equal(2, search.Results.Count);
        Assert.Contains("not applied", search.Summary, StringComparison.Ordinal);
        Assert.True(_host.Synchronized >= 2);
    }

    [Fact]
    public async Task ReplaceAllCoversTheWholeScopeAndClearsTheListOnceApplied()
    {
        _host.Matches[App] = [Match(First, 10, 2, "a == null", "App")];
        var search = Create();
        await TypeAsync(search, "$x$ == null", "$x$ is null");
        await search.FindCommand.ExecuteAsync(null);
        _host.Accept = true;
        _host.ReplaceResult = new(new([new(First, 0, [new(10, 9, "a is null")], "HASH")], ["1 match inside another match was left out; search again after applying to replace it."]), 1, Nested: 1);
        await search.ReplaceAllCommand.ExecuteAsync(null);
        Assert.Null(_host.Replace!.Targets);
        Assert.Null(_host.Replace.Search.ProjectPath);
        Assert.True(_host.Applied);
        Assert.Empty(search.Results);
        Assert.Contains("Replaced 1 match in 1 file", search.Summary, StringComparison.Ordinal);
        Assert.Contains("left out", search.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReplaceIsRefusedWhenThePatternChangedSinceTheSearch()
    {
        _host.Matches[App] = [Match(First, 10, 2, "a == null", "App")];
        var search = Create();
        await TypeAsync(search, "$x$ == null", "$x$ is null");
        await search.FindCommand.ExecuteAsync(null);
        await TypeAsync(search, "$x$ != null");
        await search.ReplaceAllCommand.ExecuteAsync(null);
        Assert.Null(_host.Replace);
        Assert.Contains("Find again", search.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWorkerErrorIsShownAndNothingIsReviewed()
    {
        _host.Matches[App] = [Match(First, 10, 2, "a == null", "App")];
        var search = Create();
        await TypeAsync(search, "$x$ == null", "$x$ is null");
        await search.FindCommand.ExecuteAsync(null);
        _host.ReplaceResult = new(null, 0, Error: "Write what the matches are replaced with.");
        await search.ReplaceAllCommand.ExecuteAsync(null);
        Assert.Null(_host.Reviewed);
        Assert.Equal("Write what the matches are replaced with.", search.Summary);
    }

    [Fact]
    public async Task SavedSearchesAndTheLastSearchRoundTripPerWorkspace()
    {
        var search = Create();
        await search.OpenCommand.ExecuteAsync(null);
        search.Example = StructuralSearchViewModel.Examples.Single(example => example.Pattern == "$x$.Result");
        await search.Analysis;
        await search.Analysis;
        search.Scope = StructuralSearchViewModel.Scopes.Single(scope => scope.Scope == StructuralSearchScope.CurrentProject);
        search.SaveName = "Blocking waits";
        await search.SaveSearchCommand.ExecuteAsync(null);
        await TypeAsync(search, "$x$ == null", "$x$ is null");
        // The last search is kept when a search runs: the project scope needs a file of a project in front.
        _host.ActiveProjectPath = App;
        await search.FindCommand.ExecuteAsync(null);
        Assert.Contains(_host.Requests, request => !request.AnalyzeOnly && request.Pattern == "$x$ == null");

        var again = Create();
        await again.OpenCommand.ExecuteAsync(null);
        await again.Analysis;
        Assert.Equal("$x$ == null", again.Pattern);
        Assert.Equal("$x$ is null", again.Replacement);
        var saved = Assert.Single(again.SavedSearches);
        Assert.Equal("Blocking waits", saved.Name);
        Assert.Equal(StructuralSearchScope.CurrentProject, saved.Scope);
        Assert.Contains(saved.Placeholders!, item => item.Name == "x" && item.TypeName == "System.Threading.Tasks.Task");

        again.SelectedSaved = saved;
        await again.Analysis;
        await again.Analysis;
        Assert.Equal("$x$.Result", again.Pattern);
        Assert.Equal(StructuralSearchScope.CurrentProject, again.Scope.Scope);
        Assert.Equal("System.Threading.Tasks.Task", again.Placeholders.Single().TypeName);

        await again.DeleteSavedCommand.ExecuteAsync(saved);
        var third = Create();
        await third.OpenCommand.ExecuteAsync(null);
        Assert.Empty(third.SavedSearches);
    }

    [Fact]
    public async Task AtMostTwentySearchesAreKept()
    {
        var search = Create();
        await search.OpenCommand.ExecuteAsync(null);
        await TypeAsync(search, "$x$ == null");
        for (int index = 0; index < StructuralSearchViewModel.SavedLimit; index++)
        {
            search.SaveName = "Search " + index;
            await search.SaveSearchCommand.ExecuteAsync(null);
        }
        search.SaveName = "One too many";
        await search.SaveSearchCommand.ExecuteAsync(null);
        Assert.Equal(StructuralSearchViewModel.SavedLimit, search.SavedSearches.Count);
        Assert.Contains("Delete one", search.Summary, StringComparison.Ordinal);
        // Saving under a name that is kept already replaces it.
        search.SaveName = "Search 3";
        await search.SaveSearchCommand.ExecuteAsync(null);
        Assert.Equal(StructuralSearchViewModel.SavedLimit, search.SavedSearches.Count);
    }

    [Fact]
    public async Task WithoutTheLanguageServiceThePatternLineSaysWhy()
    {
        _host.IsLanguageServiceConnected = false;
        var search = Create();
        await TypeAsync(search, "$x$ == null");
        Assert.True(search.PatternFailed);
        Assert.Contains("language service", search.PatternStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheShellOffersTheCommandAndTheOverlaySuppressesTheNativePreview()
    {
        await using var test = new ShellTestContext();
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">structural";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Structural search and replace…" && entry.Category == "Edit");
        test.Shell.Palette.CloseCommand.Execute(null);
        await test.Shell.OpenStructuralSearchCommand.ExecuteAsync(null);
        Assert.True(test.Shell.StructuralSearch.IsOpen);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        test.Shell.StructuralSearch.CloseCommand.Execute(null);
        Assert.False(test.Shell.StructuralSearch.IsOpen);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
    }
}
