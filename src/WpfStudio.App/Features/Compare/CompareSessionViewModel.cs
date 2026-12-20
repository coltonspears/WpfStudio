using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text.Compare;

namespace WpfStudio.App.Features.Compare;

/// <summary>
/// One comparison of two sides (files, an editor's text, the clipboard or a saved version) shown in the shared diff view.
/// It follows its sides: a file changed on disk or an edited buffer refreshes it once the changes pause, so typing only
/// marks it stale. Files are read and judged off the UI thread, and a refresh that a newer one overtook is dropped.
/// </summary>
public sealed partial class CompareSessionViewModel : ObservableObject, IDisposable
{
    private readonly ICompareHost _host;
    private readonly IUiDispatcher _dispatcher;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<DocumentState> _followed = [];
    private OpenDocumentWatcher? _watcher;
    private CancellationTokenSource? _refresh;
    private int _version;
    private long _changedAt;
    private bool _refreshScheduled;
    private bool _largeAllowed;
    private bool _disposed;

    public CompareSessionViewModel(ICompareHost host, IUiDispatcher dispatcher, CompareSide left, CompareSide right)
    {
        _host = host;
        _dispatcher = dispatcher;
        Left = left;
        Right = right;
        Follow();
    }

    /// <summary>Raised once, when the comparison is closed and its watchers are gone.</summary>
    public event Action<CompareSessionViewModel>? Closed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(FilePath))]
    public partial CompareSide Left { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(FilePath))]
    public partial CompareSide Right { get; private set; }

    /// <summary>"left ↔ right", by short names; the window's title.</summary>
    public string Title => CompareLabels.Title(Left.ShortName, Right.ShortName);
    /// <summary>Chooses syntax highlighting: the right side's file, else the left's.</summary>
    public string? FilePath => Right.Path ?? Left.Path;

    [ObservableProperty]
    public partial string? Before { get; private set; }

    [ObservableProperty]
    public partial string? After { get; private set; }

    [ObservableProperty]
    public partial string OldLabel { get; private set; } = "";

    [ObservableProperty]
    public partial string NewLabel { get; private set; } = "";

    /// <summary>Shown instead of the diff: why the sides could not be compared.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>What the diff alone would not say, such as "only line endings differ"; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = "";

    [ObservableProperty]
    public partial CompareVerdictKind Verdict { get; private set; }

    /// <summary>Why the last refresh could not compare; <see cref="CompareProblem.None"/> when it did.</summary>
    [ObservableProperty]
    public partial CompareProblem Problem { get; private set; }

    /// <summary>On by default: the diff then reads CRLF, LF and CR alike. Off, every line break is drawn and compared.</summary>
    [ObservableProperty]
    public partial bool IgnoreLineEndings { get; set; } = true;

    partial void OnIgnoreLineEndingsChanged(bool value) => RefreshAsync(ask: false).Forget(_host.ReportFault);
    /// <summary>How long edits and file changes must pause before the comparison is refreshed.</summary>
    public TimeSpan RefreshDelay { get; set; } = TimeSpan.FromMilliseconds(400);
    /// <summary>How many refreshes have finished, for a caller that waits for the next one.</summary>
    public int Refreshes { get; private set; }

    /// <summary>The first comparison. Asks before reading a large file; returns why it could not compare, or null.</summary>
    public Task<string?> LoadAsync() => RefreshAsync(ask: true);

    [RelayCommand]
    private Task Refresh() => RefreshAsync(ask: true);

    [RelayCommand]
    private Task Swap()
    {
        (Left, Right) = (Right, Left);
        return RefreshAsync(ask: false);
    }

    /// <summary>What a side can change to: the open tabs (except the one it shows), then any file.</summary>
    public IReadOnlyList<CompareChoice> ChoicesFor(bool left)
    {
        var current = left ? Left : Right;
        var choices = new List<CompareChoice>();
        foreach (var document in _host.OpenDocuments)
        {
            if (current.Kind == CompareSideKind.Editor && ReferenceEquals(current.Document, document)) continue;
            choices.Add(new(document.Name, System.IO.Path.GetDirectoryName(document.Path) ?? "", () => ChooseAsync(left, CompareSide.Editor(document)), FileIconKindConverter.KindFor(document.Path)));
        }
        choices.Add(new("Browse for a file…", "", () => BrowseAsync(left)));
        return choices;
    }

    /// <summary>Runs a choice from a side's menu; a fault reaches the shell's status line.</summary>
    public void Choose(CompareChoice choice) => choice.Choose().Forget(_host.ReportFault);

    /// <summary>Picks a file on disk for one side, starting in that side's folder or else the other side's.</summary>
    public async Task BrowseAsync(bool left)
    {
        var start = (left ? Left : Right).Folder ?? (left ? Right : Left).Folder;
        var path = await _host.PickFileAsync(left ? "Choose the file for the left side" : "Choose the file for the right side", start);
        if (path is not null && !_disposed) await ChooseAsync(left, CompareSide.File(path));
    }

    public Task ChooseAsync(bool left, CompareSide side)
    {
        if (_disposed) return Task.CompletedTask;
        if (left) Left = side; else Right = side;
        // Consent to compare a large file was for that file.
        _largeAllowed = false;
        Follow();
        return RefreshAsync(ask: true);
    }

    /// <summary>An editor this comparison follows was closed: its side becomes the file on disk.</summary>
    public void DocumentClosed(DocumentState document)
    {
        if (_disposed) return;
        bool changed = false;
        if (ReferenceEquals(Left.Document, document))
        {
            Left = CompareSide.File(document.Path);
            changed = true;
        }
        if (ReferenceEquals(Right.Document, document))
        {
            Right = CompareSide.File(document.Path);
            changed = true;
        }
        if (!changed) return;
        Follow();
        ScheduleRefresh();
    }

    /// <summary>Follows each side: editors through their text, files through a watcher on their folders.</summary>
    private void Follow()
    {
        foreach (var document in _followed)
        {
            document.ContentChanged -= DocumentEdited;
            document.PropertyChanged -= DocumentSaved;
        }
        _followed.Clear();
        foreach (var document in new[] { Left.Document, Right.Document }.OfType<DocumentState>().Distinct())
        {
            document.ContentChanged += DocumentEdited;
            document.PropertyChanged += DocumentSaved;
            _followed.Add(document);
        }
        var paths = new[] { Left, Right }.Where(side => side.IsOnDisk).Select(side => side.Path!).ToList();
        if (paths.Count == 0)
        {
            _watcher?.Dispose();
            _watcher = null;
            return;
        }
        _watcher ??= new OpenDocumentWatcher(() => _dispatcher.Post(ScheduleRefresh));
        _watcher.Watch(paths);
    }

    // Raised on every keystroke: it only notes the time. The refresh runs once typing pauses.
    private void DocumentEdited(object? sender, EventArgs args) => ScheduleRefresh();

    // A save changes no text but does change the "(unsaved edits)" in the label.
    private void DocumentSaved(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(DocumentState.DiskHash) or nameof(DocumentState.SavedText)) ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        if (_disposed) return;
        _changedAt = Environment.TickCount64;
        if (_refreshScheduled) return;
        _refreshScheduled = true;
        RefreshWhenQuietAsync().Forget(_host.ReportFault);
    }

    private async Task RefreshWhenQuietAsync()
    {
        try
        {
            var delay = (long)RefreshDelay.TotalMilliseconds;
            for (long wait = delay; wait > 0; wait = Volatile.Read(ref _changedAt) + delay - Environment.TickCount64)
                await Task.Delay(TimeSpan.FromMilliseconds(wait), _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            _refreshScheduled = false;
        }
        await RefreshAsync(ask: false);
    }

    /// <summary>
    /// Reads both sides and hands them to the diff view. With <paramref name="ask"/> a large file is compared once the user
    /// agrees; without it (a refresh nobody asked for) the view says what Refresh would do. Returns why the sides could not be
    /// compared, or null.
    /// </summary>
    private async Task<string?> RefreshAsync(bool ask)
    {
        if (_disposed) return null;
        var version = ++_version;
        _refresh?.Cancel();
        _refresh?.Dispose();
        _refresh = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _refresh.Token;
        // Read on the UI thread, where the editor writes its text and the labels' "(unsaved edits)" is decided.
        var (left, right, ignore, allowLarge) = (Left, Right, IgnoreLineEndings, _largeAllowed);
        var (leftName, rightName) = (left.Name, right.Name);
        string? leftText = TextOf(left), rightText = TextOf(right);
        ComparePrepared prepared;
        try
        {
            prepared = await Task.Run(() => Prepare(left, leftText, right, rightText, ignore, allowLarge), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return null;
        }
        if (version != _version || _disposed) return null;
        if (prepared.Problem == CompareProblem.Large && ask)
        {
            if (!await _host.ConfirmAsync("Compare a large file", prepared.Message + " Compare it anyway?"))
            {
                if (_disposed) return null;
                Show(prepared with { Message = prepared.Message + " Choose Refresh to compare it anyway." }, leftName, rightName);
                return prepared.Message;
            }
            // Whatever refreshed while the question was open, this one reads with consent and supersedes it.
            if (_disposed) return null;
            _largeAllowed = true;
            return await RefreshAsync(ask: false);
        }
        if (prepared.Problem == CompareProblem.Large) prepared = prepared with { Message = prepared.Message + " Choose Refresh to compare it anyway." };
        Show(prepared, leftName, rightName);
        return prepared.Problem == CompareProblem.None ? null : prepared.Message;
    }

    private void Show(ComparePrepared prepared, string leftName, string rightName)
    {
        OldLabel = CompareLabels.Side(leftName, prepared.Left);
        NewLabel = CompareLabels.Side(rightName, prepared.Right);
        Verdict = prepared.Verdict;
        Problem = prepared.Problem;
        Note = prepared.Note;
        if (prepared.Problem == CompareProblem.None)
        {
            Message = null;
            Before = prepared.Before;
            After = prepared.After;
        }
        else
        {
            Message = prepared.Message;
            Before = After = null;
        }
        Refreshes++;
    }

    private static string? TextOf(CompareSide side) => side.Kind switch
    {
        CompareSideKind.Editor => side.Document!.Content,
        CompareSideKind.Clipboard => side.Text ?? "",
        _ => null
    };

    private sealed record ComparePrepared(CompareContent? Left, CompareContent? Right, CompareProblem Problem, string Message,
        CompareVerdictKind Verdict = CompareVerdictKind.Different, string Note = "", string? Before = null, string? After = null);

    /// <summary>Off the UI thread: reads files, judges the difference and marks line breaks when they are compared.</summary>
    private static ComparePrepared Prepare(CompareSide left, string? leftText, CompareSide right, string? rightText, bool ignoreLineEndings, bool allowLarge)
    {
        var (leftRead, rightRead) = (Read(left, leftText, allowLarge), Read(right, rightText, allowLarge));
        if (!leftRead.IsReadable || !rightRead.IsReadable)
        {
            // A refusal outranks a question: there is no point agreeing to a large file when the other side is binary.
            var problem = new[] { leftRead, rightRead }.Where(read => !read.IsReadable).OrderBy(read => read.Problem == CompareProblem.Large ? 1 : 0).First();
            return new(leftRead.Content, rightRead.Content, problem.Problem, problem.Message);
        }
        var (before, after) = (leftRead.Content!, rightRead.Content!);
        var verdict = CompareVerdict.Judge(before, after, ignoreLineEndings);
        return ignoreLineEndings
            ? new(before, after, CompareProblem.None, "", verdict.Kind, verdict.Note, before.Text, after.Text)
            : new(before, after, CompareProblem.None, "", verdict.Kind, verdict.Note, CompareInput.ShowLineEndings(before.Text), CompareInput.ShowLineEndings(after.Text));
    }

    private static CompareFileRead Read(CompareSide side, string? text, bool allowLarge) => side.Kind switch
    {
        CompareSideKind.Editor => new(CompareContent.FromText(text ?? "", side.Document!.Encoding), CompareProblem.None, ""),
        CompareSideKind.Clipboard => new(CompareContent.FromText(text ?? ""), CompareProblem.None, ""),
        _ => CompareInput.ReadFile(side.Path!, allowLarge)
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        _refresh?.Dispose();
        _refresh = null;
        foreach (var document in _followed)
        {
            document.ContentChanged -= DocumentEdited;
            document.PropertyChanged -= DocumentSaved;
        }
        _followed.Clear();
        _watcher?.Dispose();
        _watcher = null;
        Closed?.Invoke(this);
    }
}
