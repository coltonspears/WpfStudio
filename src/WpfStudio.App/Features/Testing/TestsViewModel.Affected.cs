using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Api;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Testing;

/// <summary>What Run affected tests needs from the shell beyond <see cref="ITestHost"/>.</summary>
public interface IAffectedTestsHost
{
    /// <summary>
    /// The files Git reports as changed since the last commit, staged or not, untracked, renamed or deleted, as full paths. Null when the
    /// workspace is not in a Git repository or Git cannot be run.
    /// </summary>
    Task<IReadOnlyList<string>?> GetChangesSinceCommitAsync(CancellationToken cancel);
}

/// <summary>Which changes Run affected tests looks at.</summary>
public enum AffectedTestsBaseline { LastTestRun, LastCommit }

/// <summary>
/// Run affected tests: the tests that the files changed since a baseline can affect, as the language service works them out, and no
/// others. The changes since the last test run are the files saved in WpfStudio since all tests, or all affected tests, last ran to the
/// end; until such a run, and outside the editor, Git's changes stand in for them.
/// </summary>
public sealed partial class TestsViewModel
{
    // Each file saved since the changes were last tested, with a number that grows with each save, so that a save during a run is kept.
    private readonly Dictionary<string, int> _changes = new(StringComparer.OrdinalIgnoreCase);
    private int _saves;
    // A run that tested the changes ended well in this session, so the saves since are all the changes there are.
    private bool _hasTestedChanges;

    public static IReadOnlyList<Choice<AffectedTestsBaseline>> Baselines { get; } =
    [
        new(AffectedTestsBaseline.LastTestRun, "Since the last test run", "Files saved since all tests, or the affected tests, last ran to the end. Before the first such run, the changes Git reports."),
        new(AffectedTestsBaseline.LastCommit, "Since the last commit", "Every file Git reports as changed, staged or not, and new files."),
    ];

    [ObservableProperty]
    public partial AffectedTestsBaseline Baseline { get; set; }

    /// <summary>Runs the affected tests each time a build or rebuild succeeds. Off unless chosen.</summary>
    [ObservableProperty]
    public partial bool RunsAffectedAfterBuild { get; set; }

    /// <summary>What the last Run affected tests found: how many tests, in how many projects, for how many changed files.</summary>
    [ObservableProperty]
    public partial string AffectedSummary { get; private set; } = "";

    /// <summary>The changed files behind <see cref="AffectedSummary"/>, for its tooltip.</summary>
    [ObservableProperty]
    public partial string AffectedDetail { get; private set; } = "";

    /// <summary>Works out the tests the changes affect, says how many, and runs them. Nothing runs when none is affected, and the pane says so.</summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunAffectedAsync() => _playlistKeys is null ? RunAffectedTestsAsync(quiet: false, default) : RunAffectedInPlaylistAsync();

    /// <param name="quiet">Started by a build: when nothing is affected, only the pane says so and the build's status stays.</param>
    public Task RunAffectedTestsAsync(bool quiet, CancellationToken cancel) => RunAsync(token => ChooseAffectedAsync(quiet, token), debug: false, cancel, settles: true);

    /// <summary>A build or rebuild succeeded. Runs the affected tests when that was chosen, once the build has let go of the workspace.</summary>
    public void BuildSucceeded()
    {
        if (!RunsAffectedAfterBuild || IsRunning || _host.WorkspacePath is null) return;
        // Another operation that started meanwhile keeps the workspace, and then this run does not start.
        _dispatcher.Post(() =>
        {
            if (!IsRunning) RunAffectedTestsAsync(quiet: true, _host.Lifetime).Forget();
        });
    }

    private void NoteChanged(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        _changes[Path.GetFullPath(path)] = ++_saves;
    }

    private void ForgetChanges()
    {
        _changes.Clear();
        _hasTestedChanges = false;
        AffectedSummary = "";
        AffectedDetail = "";
    }

    private Dictionary<string, int> SnapshotChanges() => new(_changes, StringComparer.OrdinalIgnoreCase);

    /// <summary>The run that started with <paramref name="tested"/> ended well: those saves are tested, and later ones are not.</summary>
    private void Settle(IReadOnlyDictionary<string, int> tested)
    {
        foreach (var (path, save) in tested) if (_changes.TryGetValue(path, out var now) && now == save) _changes.Remove(path);
        _hasTestedChanges = true;
    }

    private async Task<IReadOnlyList<TestKey>?> ChooseAffectedAsync(bool quiet, CancellationToken token)
    {
        void Tell(string text, string detail = "")
        {
            AffectedSummary = text;
            AffectedDetail = detail;
            if (!quiet) _host.ReportStatus(text);
        }
        if (!_workspace.IsConnected)
        {
            Tell("The language service is not running, so the affected tests are not known. Run all tests instead.");
            return null;
        }
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Baseline == AffectedTestsBaseline.LastTestRun) paths.UnionWith(_changes.Keys);
        bool fromGit = Baseline == AffectedTestsBaseline.LastCommit || !_hasTestedChanges;
        var committed = fromGit && _host is IAffectedTestsHost host ? await host.GetChangesSinceCommitAsync(token) : null;
        if (committed is not null) paths.UnionWith(committed);
        if (paths.Count == 0)
        {
            Tell(Baseline == AffectedTestsBaseline.LastCommit
                ? committed is null ? "There is no last commit to compare with: the workspace is not in a Git repository, or Git is not installed. Choose Since the last test run."
                    : "Nothing changed since the last commit, so no test is affected"
                : _hasTestedChanges ? "Nothing changed since the tests last ran, so no test is affected"
                : "No change is known yet. Run all tests once; from then on Run affected tests runs what your edits reach.");
            return null;
        }
        var result = await _workspace.GetAffectedTestsAsync(new([.. paths]), token);
        var files = Plural(result.ChangedFiles, "changed file");
        var detail = string.Join(Environment.NewLine, paths.Order(StringComparer.OrdinalIgnoreCase).Take(20).Select(path => Relative(path)))
            + (paths.Count > 20 ? Environment.NewLine + $"and {paths.Count - 20:N0} more" : "")
            + (result.Status is { } note ? Environment.NewLine + Environment.NewLine + note : "");
        if (result.Tests.Count == 0)
        {
            Tell(result.ChangedFiles == 0 ? $"No test is affected: none of the {Plural(paths.Count, "changed file")} belongs to a loaded project"
                : result.Status is { } why && result.IsNarrowed ? why : $"No test is affected by the {files}", detail);
            return null;
        }
        Tell($"{Plural(result.Tests.Count, "test")} in {Plural(result.Projects, "project")} affected by {files}" + (result.IsNarrowed ? "" : ", not narrowed down by use"), detail);
        return [.. result.Tests.Select(test => new TestKey(test.ProjectPath, test.ClassName, test.Method))];
    }

    private string Relative(string path) => _host.WorkspacePath is { } workspace && Path.GetDirectoryName(workspace) is { Length: > 0 } folder
        && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? Path.GetRelativePath(folder, path) : path;

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count:N0} {noun}s";
}
