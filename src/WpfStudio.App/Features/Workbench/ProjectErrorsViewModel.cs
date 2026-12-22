using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.App.Features.Workbench;

/// <summary>
/// The compiler errors edits caused in files that are not open. The language worker finds them by compiling the edited project and
/// the projects that depend on it; an open file's own analysis is fresher and says more, so it answers for that file instead.
/// </summary>
public sealed partial class ProjectErrorsViewModel : ObservableObject, IDisposable
{
    // Checking a row of projects announces each one. Reading once for several of them is enough to follow along.
    private static readonly TimeSpan ReadDelay = TimeSpan.FromMilliseconds(100);
    private static readonly ProjectErrorsResult Nothing = new([], 0, 0);
    private readonly WorkspaceClient _workspace;
    private readonly IUiDispatcher _dispatcher;
    private readonly Action _changed;
    private readonly CancellationToken _lifetime;
    private IReadOnlyList<WorkspaceDiagnostic> _errors = [];
    private int _readPending;
    private int _reads;
    private int _shown;
    private bool _disposed;

    /// <param name="changed">Called on the dispatcher after the list became a different one.</param>
    public ProjectErrorsViewModel(WorkspaceClient workspace, IUiDispatcher dispatcher, Action changed, CancellationToken lifetime)
    {
        _workspace = workspace;
        _dispatcher = dispatcher;
        _changed = changed;
        _lifetime = lifetime;
        workspace.ProjectErrorsChanged += WorkerErrorsChanged;
    }

    /// <summary>What is still being checked, or that the list is cut short; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    /// <summary>The errors no open editor answers for. <paramref name="listed"/> are the ones the editors report.</summary>
    public IEnumerable<WorkspaceDiagnostic> Beyond(IEnumerable<EditorViewModel> editors, IReadOnlyCollection<WorkspaceDiagnostic> listed)
    {
        if (_errors.Count == 0) return [];
        // A tab opened from this list has nothing to say before its first analysis, and the row it was opened from should not blink.
        var answered = editors.Where(editor => editor.HasAnalyzed).Select(editor => editor.State.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var projectWide = listed.Where(diagnostic => diagnostic.Path is null).Select(diagnostic => (diagnostic.Id, diagnostic.Message)).ToHashSet();
        return _errors.Where(error => error.Path is { } path ? !answered.Contains(path) : !projectWide.Contains((error.Id, error.Message)));
    }

    // Raised on the worker connection's thread, or while a load holds it.
    private void WorkerErrorsChanged(object? sender, EventArgs args)
    {
        if (Interlocked.Exchange(ref _readPending, 1) == 0) ReadAsync().Forget();
    }

    private async Task ReadAsync()
    {
        try
        {
            await Task.Delay(ReadDelay, _lifetime).ConfigureAwait(false);
            // A change from here on may have missed this answer, so it asks for another.
            Volatile.Write(ref _readPending, 0);
            int read = Interlocked.Increment(ref _reads);
            ProjectErrorsResult result;
            try
            {
                result = _workspace.IsConnected ? await _workspace.GetProjectErrorsAsync(_lifetime).ConfigureAwait(false) : Nothing;
            }
            // The worker stopped or is being replaced, and what it knew went with it.
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                result = Nothing;
            }
            await _dispatcher.InvokeAsync(() => Show(read, result), _lifetime).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }

    private void Show(int read, ProjectErrorsResult result)
    {
        if (_disposed || read < _shown) return;
        _shown = read;
        Status = result.PendingProjects > 0 ? $"Checking {result.PendingProjects:N0} {(result.PendingProjects == 1 ? "project" : "projects")} for errors…"
            : result.Total > result.Errors.Count ? $"First {result.Errors.Count:N0} of {result.Total:N0} C# errors" : "";
        if (_errors.SequenceEqual(result.Errors)) return;
        _errors = result.Errors;
        _changed();
    }

    public void Dispose()
    {
        _disposed = true;
        _workspace.ProjectErrorsChanged -= WorkerErrorsChanged;
    }
}
