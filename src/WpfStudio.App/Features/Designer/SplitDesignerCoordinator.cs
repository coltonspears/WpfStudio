using System.ComponentModel;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.Features.Designer;

/// <summary>What the split tabs need from the shell.</summary>
public interface ISplitDesignerShell
{
    DesignerViewModel Designer { get; }

    EditorPreferences Editor { get; }

    EditorViewModel? ActiveDocument { get; }

    /// <summary>
    /// Points the designer at <paramref name="editor"/> without showing the designer pane, unless <paramref name="isWanted"/>
    /// says the split no longer wants it by the time an earlier close has finished. Returns why it could not, or null.
    /// </summary>
    Task<string?> PreviewInSplitAsync(EditorViewModel editor, Func<bool> isWanted);

    /// <summary>The designer's file was opened for a split, not by the designer pane or its commands.</summary>
    bool SplitOwnsPreview { get; }

    /// <summary>Opens the full designer for <paramref name="editor"/>.</summary>
    Task OpenDesignerAsync(EditorViewModel editor);

    void Post(Action action);

    Task RunOnUiAsync(Action action);

    void ReportBackgroundFault(Exception fault);
}

/// <summary>
/// Owns every split XAML tab. There is one designer, so one split at a time is live: the active tab's when its preview
/// is on screen, otherwise the split already live while it stays on screen. A split that is hidden, folded or not
/// chosen holds no preview: its view binds to nothing, so it has no native surface and no lease, and an interaction
/// running in it ends. The splits and their layouts are remembered per workspace in the WpfStudio profile.
/// </summary>
public sealed class SplitDesignerCoordinator : ISplitDesignerHost, IDisposable
{
    private readonly ISplitDesignerShell _shell;
    private readonly WorkspaceStateStore<SplitDocumentState> _store;
    private readonly SplitViewBook _book = new();
    private readonly List<XamlSplitViewModel> _splits = [];

    // Changes made while a workspace's book loads are written into it once it has loaded, instead of being lost or overwriting it.
    private readonly HashSet<XamlSplitViewModel> _changedWhileLoading = [];
    private string? _workspacePath;
    private long _workspaceGeneration;
    private bool _loading;
    private XamlSplitViewModel? _live;
    private XamlSplitViewModel? _chosen;
    private long _openGeneration;

    public SplitDesignerCoordinator(ISplitDesignerShell shell, WorkspaceStateStore<SplitDocumentState> store)
    {
        _shell = shell;
        _store = store;
        _shell.Designer.PropertyChanged += DesignerChanged;
    }

    public void Dispose()
    {
        _shell.Designer.PropertyChanged -= DesignerChanged;
    }

    public DesignerViewModel Designer => _shell.Designer;

    public EditorPreferences Preferences => _shell.Editor;

    /// <summary>The split the designer serves now, if any.</summary>
    public XamlSplitViewModel? Live => _live;

    public IReadOnlyList<XamlSplitViewModel> Splits => _splits;

    /// <summary>The last save, for tests and for an orderly shutdown to wait on.</summary>
    public Task PendingSave { get; private set; } = Task.CompletedTask;

    /// <summary>The load of the current workspace's splits.</summary>
    public Task PendingLoad { get; private set; } = Task.CompletedTask;

    /// <summary>Gives every open XAML editor its split and drops the splits of closed ones.</summary>
    public void Synchronize(IReadOnlyCollection<EditorViewModel> documents)
    {
        foreach (var split in _splits.Where(split => !documents.Contains(split.Editor)).ToArray())
        {
            _splits.Remove(split);
            _changedWhileLoading.Remove(split);
            split.Detach();
            if (ReferenceEquals(_chosen, split))
            {
                _chosen = null;
            }

            if (ReferenceEquals(_live, split))
            {
                SetLive(null);
            }
        }

        foreach (var editor in documents.Where(editor => editor.IsXaml && editor.Split is null))
        {
            var split = new XamlSplitViewModel(editor, this);
            split.Apply(_book.StateFor(editor.State.Path, Preferences.SplitEveryXamlFile));
            editor.Split = split;
            _splits.Add(split);
        }

        UpdateLive();
    }

    public void ActiveDocumentChanged()
    {
        _chosen = null;
        UpdateLive();
    }

    /// <summary>Loads the splits remembered for the workspace now open and applies them to the open tabs.</summary>
    public void WorkspaceChanged(string? path)
    {
        if (string.Equals(path, _workspacePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _workspacePath = path;
        var generation = ++_workspaceGeneration;
        _book.Clear();
        _changedWhileLoading.Clear();
        _loading = path is not null;
        PendingLoad = path is null ? Task.CompletedTask : LoadAsync(path, generation);
        PendingLoad.Forget(_shell.ReportBackgroundFault);
    }

    private async Task LoadAsync(string path, long generation)
    {
        IReadOnlyList<SplitDocumentState> entries = [];
        try
        {
            entries = await _store.LoadAsync(path);
        }
        finally
        {
            // The store reads off the UI thread; the tabs change on it. A failed read leaves an empty book that saves normally.
            await _shell.RunOnUiAsync(() =>
            {
                if (generation == _workspaceGeneration)
                {
                    ApplyLoaded(entries);
                }
            });
        }
    }

    private void ApplyLoaded(IReadOnlyList<SplitDocumentState> entries)
    {
        _loading = false;
        _book.Load(entries);
        bool changed = false;
        foreach (var split in _splits)
        {
            if (_changedWhileLoading.Contains(split))
            {
                changed |= _book.SetLayout(split.Path, split.IsSplit, split.Layout);
            }
            else
            {
                split.Apply(_book.StateFor(split.Path, Preferences.SplitEveryXamlFile));
            }
        }

        _changedWhileLoading.Clear();
        if (changed)
        {
            Save();
        }

        UpdateLive();
    }

    void ISplitDesignerHost.SplitChanged(XamlSplitViewModel split)
    {
        // A file split for the first time takes the layout chosen last, which may be newer than the one it opened with.
        if (split.IsSplit && !_loading && !_book.Contains(split.Path))
        {
            split.Apply(new(split.Path, true, _book.LastLayout));
        }

        if (_loading)
        {
            _changedWhileLoading.Add(split);
        }
        else if (_book.SetSplit(split.Path, split.IsSplit))
        {
            Save();
        }

        if (!split.IsSplit)
        {
            split.Note = "";
        }

        UpdateLive();
    }

    void ISplitDesignerHost.LayoutChanged(XamlSplitViewModel split)
    {
        if (_loading)
        {
            _changedWhileLoading.Add(split);
        }
        else if (_book.SetLayout(split.Path, split.IsSplit, split.Layout))
        {
            Save();
        }

        UpdateLive();
    }

    void ISplitDesignerHost.ShownChanged(XamlSplitViewModel split)
    {
        UpdateLive();
    }

    void ISplitDesignerHost.ShowPreviewHere(XamlSplitViewModel split)
    {
        _chosen = split;
        UpdateLive();
    }

    // The tracker closes the designer when the project context changes; it handles that change before the shell's
    // dispatcher runs this, so the reopen waits for that close and then previews with the new context.
    void ISplitDesignerHost.ProjectContextChanged(XamlSplitViewModel split) => _shell.Post(() =>
    {
        if (ReferenceEquals(_live, split))
        {
            Open(split);
        }
    });

    Task ISplitDesignerHost.OpenDesignerAsync(XamlSplitViewModel split) => _shell.OpenDesignerAsync(split.Editor);

    /// <summary>Chooses the split the designer serves: the one asked for, the active tab's, the one live now, then any on screen.</summary>
    private void UpdateLive()
    {
        static bool Candidate(XamlSplitViewModel? split) => split is { ShowsSplit: true, IsShown: true, IsPreviewCollapsed: false };

        var active = _shell.ActiveDocument?.Split;
        var next = Candidate(_chosen)
            ? _chosen
            : Candidate(active)
                ? active
                : Candidate(_live)
                    ? _live
                    : _splits.FirstOrDefault(Candidate);
        SetLive(next);
    }

    private void SetLive(XamlSplitViewModel? split)
    {
        if (ReferenceEquals(_live, split))
        {
            if (split is not null
                && !string.Equals(Designer.SourcePath, split.Path, StringComparison.OrdinalIgnoreCase)
                && split.Note.Length == 0)
            {
                Open(split);
            }

            return;
        }

        var previous = _live;
        _live = split;
        if (previous is not null)
        {
            previous.IsLive = false;
            // The native child belongs to the split's view; end the interaction before that view lets go of it.
            if (Designer.IsInteractingInSplit && Designer.ExitInteractionCommand.CanExecute(null))
            {
                Designer.ExitInteractionCommand.Execute(null);
            }
        }

        if (split is null)
        {
            ReleaseSplitPreview();
            return;
        }

        split.IsLive = true;
        if (!string.Equals(Designer.SourcePath, split.Path, StringComparison.OrdinalIgnoreCase))
        {
            Open(split);
        }
    }

    private void Open(XamlSplitViewModel split)
    {
        var generation = ++_openGeneration;
        split.Note = "";
        OpenAsync().Forget(_shell.ReportBackgroundFault);

        async Task OpenAsync()
        {
            var problem = await _shell.PreviewInSplitAsync(
                split.Editor,
                () => generation == _openGeneration && ReferenceEquals(_live, split));
            if (generation == _openGeneration && ReferenceEquals(_live, split))
            {
                split.Note = problem ?? "";
            }
            // The split was hidden while its file opened: that preview has no view left to show it in.
            else if (_live is null && string.Equals(Designer.SourcePath, split.Path, StringComparison.OrdinalIgnoreCase))
            {
                ReleaseSplitPreview();
            }
        }
    }

    /// <summary>
    /// With no split live, a preview a split opened would go on rendering every edit with nowhere to show it, so it is
    /// released. A preview the designer pane opened is its own and stays.
    /// </summary>
    private void ReleaseSplitPreview()
    {
        if (_live is not null || !_shell.SplitOwnsPreview || Designer.SourcePath is null)
        {
            return;
        }

        _openGeneration++;
        Designer.ReleaseSplitSource();
    }

    private void DesignerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(DesignerViewModel.SourcePath))
        {
            return;
        }

        // The designer was pointed at another file, by its own pane or the Preview button: this split lets go
        // until it is chosen again, rather than taking the designer back.
        if (_live is { } live
            && Designer.SourcePath is { } source
            && !string.Equals(source, live.Path, StringComparison.OrdinalIgnoreCase))
        {
            _live = null;
            _chosen = null;
            _openGeneration++;
            live.IsLive = false;
        }

        foreach (var split in _splits)
        {
            split.NotifyDesignerSource();
        }
    }

    private void Save()
    {
        if (_workspacePath is not { } path)
        {
            return;
        }

        PendingSave = _store.SaveAsync(path, _book.Snapshot());
        PendingSave.Forget(_shell.ReportBackgroundFault);
    }
}
