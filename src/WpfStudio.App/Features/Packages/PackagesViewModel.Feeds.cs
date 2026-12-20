using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WpfStudio.Contracts;
using WpfStudio.Core.Packages;

namespace WpfStudio.App.Features.Packages;

/// <summary>
/// Browse on any source: one source at a time or every enabled source at once ("All sources"), the sign-in state of a source that wants
/// credentials, each source's problem under the results, and what packageSourceMapping says about a package. Searches do not make the
/// pane busy: the query stays editable, and a new search, query, source or project cancels the one before it. Called on the UI thread.
/// </summary>
public partial class PackagesViewModel
{
    /// <summary>The first entry of the source dropdown when there are several sources: searches every enabled source at the same time.</summary>
    public static PackageSource AllSources { get; } = new("All sources", "*");
    /// <summary>How many workspaces remember their source; the oldest is forgotten first.</summary>
    private const int RememberedSources = 100;
    private CancellationTokenSource? _search;
    private int _searchGeneration;
    private PackageFeedMapping _mapping = PackageFeedMapping.None;
    private PackageSettings _settings = new();
    private Task? _settingsLoad;

    /// <summary>The sources a search could not search, each with what to do, listed under the results.</summary>
    public ObservableCollection<PackageFeedProblemRow> SourceProblems { get; } = [];
    /// <summary>The Package sources tab.</summary>
    public PackageFeedsViewModel Feeds { get; private set; } = null!;
    /// <summary>Runs a dotnet command in a new Terminal tab (title, folder, arguments); the shell sets it. Null shows the command to copy instead.</summary>
    public Func<string, string, IReadOnlyList<string>, Task>? RunInTerminal { get; set; }

    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsSignIn))]
    [NotifyPropertyChangedFor(nameof(SignInCommandText))]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    [NotifyCanExecuteChangedFor(nameof(TryAgainCommand))]
    public partial string SignInText { get; private set; } = "";

    public bool NeedsSignIn => SignInText.Length > 0;

    /// <summary>The command Sign in… runs, to copy when the terminal cannot run it.</summary>
    public string SignInCommandText => SignInProject is { } project ? PackageFeedCommand.Display(PackageFeedCommand.SignIn(project)) : "";

    /// <summary>What packageSourceMapping says about the package in the details; null when the solution has no mapping.</summary>
    [ObservableProperty]
    public partial string? MappingNote { get; private set; }

    private string? SignInProject => SelectedProject is { } project && project.Id != SolutionScopeId ? project.ProjectPath : null;

    /// <summary>The folder whose nuget.config chain applies: the selected project's (or the solution's) folder.</summary>
    private string? FeedDirectory => SelectedProject is { } project ? Path.GetDirectoryName(Path.GetFullPath(project.ProjectPath))
        : _workspacePath is { } path ? File.Exists(path) ? Path.GetDirectoryName(path) : path : null;

    private string? SolutionDirectory => _workspacePath is { } path ? File.Exists(path) ? Path.GetDirectoryName(path) : path : null;

    private void InitializeFeeds() =>
        Feeds = new(
            _service,
            _dialogs,
            () => FeedDirectory,
            () => SolutionDirectory,
            RunAsync,
            _saveBeforeChange,
            NewOutput,
            AfterSourcesChangedAsync,
            SearchAgainAfterSourcesChangedAsync,
            _messenger);

    // ------------------------------------------------------------------ the source dropdown, remembered per workspace

    /// <summary>Fills the dropdown, with All sources first when there are several, and selects the previous choice or the remembered one.</summary>
    private void FillSources(IEnumerable<PackageSource> sources, string? previousAddress)
    {
        var remembered = _workspacePath is { } workspace ? _settings.SourceByWorkspace?.GetValueOrDefault(workspace) : null;
        // One feed under two names is searched once, also by All sources.
        var list = sources.Where(source => !ReferenceEquals(source, AllSources)).DistinctBy(source => source.Address, StringComparer.OrdinalIgnoreCase).ToArray();
        _applyingInventory = true;
        try
        {
            Sources.Clear();
            if (list.Length > 1) Sources.Add(AllSources);
            foreach (var source in list) Sources.Add(source);
            SelectedSource = Sources.FirstOrDefault(x => x.Address.Equals(previousAddress, StringComparison.OrdinalIgnoreCase))
                ?? Sources.FirstOrDefault(x => x.Name.Equals(remembered, StringComparison.OrdinalIgnoreCase)) ?? Sources.FirstOrDefault();
        }
        finally
        {
            _applyingInventory = false;
        }
    }

    private void RememberSource(PackageSource? source)
    {
        if (_applyingInventory || _settingWorkspace || source is null || _workspacePath is not { } workspace) return;
        // The name, not the address: an address can carry a token in its query, and nothing secret goes into a settings file.
        RememberSourceAsync(workspace, source.Name).Forget();
    }

    private async Task RememberSourceAsync(string workspace, string name)
    {
        try
        {
            await EnsureSettingsAsync();
            var remembered = new Dictionary<string, string>(_settings.SourceByWorkspace ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            if (remembered.TryGetValue(workspace, out var known) && known == name) return;
            remembered.Remove(workspace);
            foreach (var old in remembered.Keys.Take(Math.Max(0, remembered.Count - RememberedSources + 1)).ToArray()) remembered.Remove(old);
            remembered[workspace] = name;
            _settings = _settings with { SourceByWorkspace = remembered };
            await _service.SaveSettingsAsync(_settings);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save remembered package source");
            Warning = "The chosen source could not be remembered: " + ex.Message;
        }
    }

    /// <summary>Loads the pane's settings once; a damaged file reads as the defaults.</summary>
    private Task EnsureSettingsAsync() => _settingsLoad ??= LoadSettingsAsync();

    private async Task LoadSettingsAsync()
    {
        PackageSettings settings;
        try
        {
            settings = await _service.LoadSettingsAsync();
        }
        catch (Exception ex)
        {
            settings = new();
            _logger.LogWarning(ex, "Failed to load package settings");
            Warning = "The package settings could not be read: " + ex.Message;
        }
        _settings = settings;
        _applyingSettings = true;
        try
        {
            CheckVulnerabilitiesOnOpen = settings.CheckVulnerabilitiesOnOpen;
        }
        finally
        {
            _applyingSettings = false;
        }
    }

    // ------------------------------------------------------------------ search

    partial void OnQueryChanged(string value) => CancelSearch();
    partial void OnIncludePrereleaseChanged(bool value) => CancelSearch();
    partial void OnPackageIdChanged(string value) => MappingNote = _mapping.Describe(value);

    /// <summary>Stops the running search; its answer, should it still arrive, is dropped.</summary>
    private void CancelSearch()
    {
        _search?.Cancel();
        _search = null;
        if (IsSearching)
        {
            IsSearching = false;
            Status = "Search cancelled.";
        }
    }

    /// <summary>Forgets the search state of the previous project or workspace.</summary>
    private void ResetSearch()
    {
        CancelSearch();
        SourceProblems.Clear();
        SignInText = "";
    }

    private async Task SearchFeedsAsync()
    {
        CancelSearch();
        if (SelectedSource is not { } source || FeedDirectory is not { } directory)
        {
            return;
        }
        var generation = ++_searchGeneration;
        using var search = new CancellationTokenSource();
        _search = search;
        var token = search.Token;
        var query = Query;
        var prerelease = IncludePrerelease;
        SearchResults.Clear();
        SourceProblems.Clear();
        SignInText = "";
        IsSearching = true;
        Status = ReferenceEquals(source, AllSources) ? "Searching every source…" : $"Searching {source.Name}…";
        try
        {
            if (ReferenceEquals(source, AllSources))
            {
                await SearchAllAsync(directory, query, prerelease, token);
            }
            else
            {
                await SearchOneAsync(source, directory, query, prerelease, token);
            }
        }
        catch (OperationCanceledException)
        {
            if (generation == _searchGeneration && !_disposed)
            {
                Status = "Search cancelled.";
            }
        }
        catch (Exception ex)
        {
            if (generation == _searchGeneration && !_disposed)
            {
                Status = ex.Message;
            }
        }
        finally
        {
            if (generation == _searchGeneration)
            {
                _search = null;
                IsSearching = false;
            }
        }
    }

    private async Task SearchOneAsync(PackageSource source, string directory, string query, bool prerelease, CancellationToken token)
    {
        var answer = await _service.SearchFeedAsync(source, directory, query, prerelease, token);
        token.ThrowIfCancellationRequested();
        foreach (var item in answer.Items) SearchResults.Add(item);
        if (answer.Problem is { } problem) ShowProblems([(source.Name, problem)], all: false);
        var count = answer.Items.Count;
        Status = answer.Problem is not null && count == 0 ? answer.Problem.Sentence
            : count == 0 ? "No packages found. Try another search or source."
            : $"{count} packages shown{(count >= PackageFeedSearch.Take ? "; narrow the search for more specific results" : "")}.";
        // A package the mapping sends elsewhere is not restored from here, whatever this source has.
        var elsewhere = answer.Items.Count(item => _mapping.Excludes(item.Id, source.Name));
        if (elsewhere > 0)
            Status += $" {elsewhere} of {(count == 1 ? "it is" : "them are")} mapped to other sources by packageSourceMapping, so restore will not take {(elsewhere == 1 ? "it" : "them")} from {source.Name}.";
    }

    /// <summary>Every enabled source at once. A source that fails is listed under the results; the others still show.</summary>
    private async Task SearchAllAsync(string directory, string query, bool prerelease, CancellationToken token)
    {
        var sources = Sources.Where(source => !ReferenceEquals(source, AllSources)).ToArray();
        var answers = await Task.WhenAll(sources.Select(source => SearchQuietlyAsync(source, directory, query, prerelease, token)));
        token.ThrowIfCancellationRequested();
        var merged = PackageFeedSearch.Merge(sources.Zip(answers, (source, answer) =>
            (source.Name, (IReadOnlyList<PackageFeedHit>)answer.Items.Select(item => new PackageFeedHit(item.Id, item.Version, item.Description, item.Authors, item.Downloads, item.ProjectUrl, item.Versions)).ToArray())));
        foreach (var row in merged)
            SearchResults.Add(new(row.Hit.Id, row.Hit.Version, row.Hit.Description, row.Hit.Authors, row.Hit.Downloads, row.Hit.ProjectUrl,
                row.Versions.Count == 0 ? [row.Hit.Version] : row.Versions, row.SourcesText));
        var problems = sources.Zip(answers).Where(pair => pair.Second.Problem is not null).Select(pair => (pair.First.Name, pair.Second.Problem!)).ToArray();
        ShowProblems(problems, all: true);
        var answered = sources.Length - problems.Length;
        Status = merged.Count == 0 && answered == 0 ? "No source could be searched. The problems are listed below."
            : (merged.Count == 0 ? "No packages found on any source." : $"{merged.Count} package{(merged.Count == 1 ? "" : "s")} from {answered} of {sources.Length} sources.")
              + (problems.Length > 0 && answered > 0 ? $" {problems.Length} source{(problems.Length == 1 ? "" : "s")} could not be searched; see below the results." : "");
    }

    private async Task<PackageFeedAnswer> SearchQuietlyAsync(PackageSource source, string directory, string query, bool prerelease, CancellationToken token)
    {
        try
        {
            return await _service.SearchFeedAsync(source, directory, query, prerelease, token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new([], PackageFeedSearch.Describe(ex.Message));
        }
    }

    private void ShowProblems(IReadOnlyList<(string Source, PackageFeedProblem Problem)> problems, bool all)
    {
        foreach (var (source, problem) in problems) SourceProblems.Add(new(source, problem.Sentence, problem.Detail));
        var signIn = problems.Where(pair => pair.Problem.NeedsSignIn).Select(pair => pair.Source).ToArray();
        SignInText = signIn.Length == 0 ? ""
            : !all ? PackageFeedSearch.SignInSentence
            : $"{string.Join(", ", signIn)} {(signIn.Length == 1 ? "needs" : "need")} you to sign in. Choose Sign in… to sign in through the .NET SDK in the terminal, then Try again.";
    }

    private bool CanSignIn() => NeedsSignIn && SignInProject is not null && RunInTerminal is not null;

    /// <summary>Restores the project with --interactive in the Terminal pane, where a credential provider can ask the user to sign in.</summary>
    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        if (SignInProject is not { } project || RunInTerminal is not { } run) return;
        try
        {
            await run("Sign in to package sources", Path.GetDirectoryName(project)!, PackageFeedCommand.SignIn(project));
            Status = "Finish signing in in the terminal, then choose Try again.";
        }
        catch (Exception ex)
        {
            Status = ex.Message + " Run the command shown here yourself, then choose Try again.";
        }
    }

    private bool CanTryAgain() => NeedsSignIn && CanSearch();

    [RelayCommand(CanExecute = nameof(CanTryAgain))]
    private Task TryAgainAsync() => SearchFeedsAsync();

    // ------------------------------------------------------------------ versions on any source

    /// <summary>The versions of a package on the chosen source, or on every source under All sources (a failing source is skipped unless all fail).</summary>
    private async Task<IReadOnlyList<string>> LoadFeedVersionsAsync(PackageSource source, string packageId, bool prerelease, CancellationToken token)
    {
        var directory = FeedDirectory ?? throw new InvalidOperationException("Open a solution or project first.");
        if (!ReferenceEquals(source, AllSources)) return await _service.GetFeedVersionsAsync(source, directory, packageId, prerelease, token);
        var sources = Sources.Where(item => !ReferenceEquals(item, AllSources)).ToArray();
        var results = await Task.WhenAll(sources.Select(async item =>
        {
            try
            {
                return (Versions: await _service.GetFeedVersionsAsync(item, directory, packageId, prerelease, token), Error: (Exception?)null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return (Versions: (IReadOnlyList<string>)Array.Empty<string>(), Error: ex);
            }
        }));
        token.ThrowIfCancellationRequested();
        if (results.Length > 0 && results.All(result => result.Error is not null)) throw new InvalidOperationException(results[0].Error!.Message);
        return PackageVersions.SortNewestFirst(results.SelectMany(result => result.Versions), prerelease);
    }

    // ------------------------------------------------------------------ source mapping and changed sources

    /// <summary>Reads packageSourceMapping for the project's folder. It is a hint: a config that cannot be read leaves no note.</summary>
    private async Task LoadMappingAsync(string projectPath, CancellationToken token)
    {
        try
        {
            _mapping = (await _service.ReadFeedConfigAsync(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, token)).Mapping;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _mapping = PackageFeedMapping.None;
        }
        token.ThrowIfCancellationRequested();
        MappingNote = _mapping.Describe(PackageId);
    }

    /// <summary>After a source was added, enabled, disabled or removed: read the sources again, and search again what was searched.</summary>
    private async Task AfterSourcesChangedAsync(CancellationToken token)
    {
        var target = SelectedProject;
        if (target is null) return;
        var sources = await _service.ReadSourcesAsync(FeedDirectory!, token);
        token.ThrowIfCancellationRequested();
        FillSources(sources, SelectedSource?.Address);
        if (target.Id != SolutionScopeId) await LoadMappingAsync(target.ProjectPath, token);
    }

    /// <summary>Called by the Package sources tab once its change and the reread are over and the pane is free again.</summary>
    internal async Task SearchAgainAfterSourcesChangedAsync()
    {
        if ((SearchResults.Count > 0 || SourceProblems.Count > 0 || Query.Length > 0) && CanSearch()) await SearchFeedsAsync();
    }
}
