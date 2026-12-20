using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Debugging.DebugThreads;

namespace WpfStudio.App.Features.DebugThreads;

/// <summary>What the threads view needs from the shell.</summary>
public interface IDebugThreadsHost
{
    /// <summary>The folder of the loaded solution, whose source counts as the solution's own code; null when nothing is loaded.</summary>
    string? SolutionDirectory { get; }
    void ShowStatus(string status);
    /// <summary>The overlay opened or closed.</summary>
    void DebugThreadsOpenChanged();
    /// <summary>Opens the file at the line as the debugger shows a frame of the stopped program.</summary>
    Task ShowSourceAsync(string path, int line);
}

public enum DebugThreadsPhase { Reading, Ready, Running, Ended, Failed }

/// <summary>
/// Every thread of the stopped program with its stack, as a list (Threads) and merged (Stacks), with what each thread is
/// doing in words. The read is one request per thread, so it shows its progress, can be stopped, and starts again at every
/// new stop while the view is open. While the program runs the lists give way to "Running": stacks of the last stop would mislead.
/// </summary>
public sealed partial class DebugThreadsViewModel : ObservableObject
{
    /// <summary>The most threads read, and frames per thread. A program with more shows the first ones and says so.</summary>
    public const int MaxThreads = 200, MaxFrames = 100;
    public const string NotStoppedStatus = "Pause the program to see its threads";

    private readonly IDebugThreadsHost host;
    private readonly IDebugThreadsSource source;
    private readonly IClipboardService clipboard;
    private CancellationTokenSource? reading;
    private DebugThreadsSnapshot? snapshot;
    private IReadOnlyList<DebugThreadsInfo> infos = [];
    /// <summary>The program stopped again, ran or ended while the view was closed, so what it holds is out of date.</summary>
    private bool stale;

    public DebugThreadsViewModel(IDebugThreadsHost host, IDebugThreadsSource source, IClipboardService clipboard)
    {
        this.host = host;
        this.source = source;
        this.clipboard = clipboard;
        source.StateChanged += OnStateChanged;
    }

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    partial void OnIsOpenChanged(bool value) => host.DebugThreadsOpenChanged();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReading), nameof(HasLists), nameof(Message))]
    public partial DebugThreadsPhase Phase { get; private set; } = DebugThreadsPhase.Running;

    public bool IsReading => Phase == DebugThreadsPhase.Reading;
    /// <summary>The tabs show only while their stacks belong to the current stop.</summary>
    public bool HasLists => Phase == DebugThreadsPhase.Ready;

    [ObservableProperty]
    public partial string ProgressText { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Message))]
    public partial string Error { get; private set; } = "";

    /// <summary>What shows in place of the lists.</summary>
    public string Message => Phase switch
    {
        DebugThreadsPhase.Reading => ProgressText,
        DebugThreadsPhase.Running => "Running. Pause the program to see its threads again.",
        DebugThreadsPhase.Ended => "The debugging session ended.",
        DebugThreadsPhase.Failed => Error,
        _ => "",
    };

    partial void OnProgressTextChanged(string value) => OnPropertyChanged(nameof(Message));

    /// <summary>The sentence about a possible deadlock or a blocked UI thread; empty when nothing stands out.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial string CountText { get; private set; } = "";

    /// <summary>0 for Threads, 1 for Stacks.</summary>
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    // ------------------------------------------------------------------ Threads tab
    public BulkObservableCollection<DebugThreadsRow> Rows { get; } = [];

    [ObservableProperty]
    public partial DebugThreadsRow? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    partial void OnFilterChanged(string value) => RefreshRows();

    public IReadOnlyList<DebugThreadsGroupChoice> GroupChoices { get; } =
        [new(DebugThreadsGroupBy.None, "None"), new(DebugThreadsGroupBy.Activity, "What it is doing"), new(DebugThreadsGroupBy.TopFrame, "Top frame"), new(DebugThreadsGroupBy.WholeStack, "Whole stack")];

    [ObservableProperty]
    public partial DebugThreadsGroupBy GroupBy { get; set; }

    partial void OnGroupByChanged(DebugThreadsGroupBy value) => RefreshRows();

    /// <summary>Leave out threads with no frame in the solution's source, such as the runtime's own.</summary>
    [ObservableProperty]
    public partial bool HideForeign { get; set; }

    partial void OnHideForeignChanged(bool value) => RefreshRows();
    public bool IsEmpty => HasLists && Rows.Count == 0;

    // ------------------------------------------------------------------ Stacks tab
    [ObservableProperty]
    public partial IReadOnlyList<DebugThreadsNodeRow> Nodes { get; private set; } = [];

    [ObservableProperty]
    public partial bool ShowRuntimeFrames { get; set; }

    partial void OnShowRuntimeFramesChanged(bool value) => RefreshTree();

    /// <summary>Opens the view and reads the threads, or only says why not when the program is not stopped.</summary>
    public async Task OpenAsync()
    {
        if (!source.IsStopped)
        {
            host.ShowStatus(NotStoppedStatus);
            return;
        }
        IsOpen = true;
        if (snapshot is null || stale || Phase != DebugThreadsPhase.Ready) await ReadAsync();
    }

    [RelayCommand]
    private void Close()
    {
        CancelRead();
        // A read stopped half way leaves nothing worth showing again.
        if (Phase == DebugThreadsPhase.Reading)
        {
            stale = true;
            Phase = DebugThreadsPhase.Failed;
        }
        IsOpen = false;
    }

    [RelayCommand]
    private Task RefreshAsync() => source.IsStopped ? ReadAsync() : Task.CompletedTask;

    /// <summary>Stops the read in progress and keeps nothing from it.</summary>
    [RelayCommand]
    private void StopReading()
    {
        if (!IsReading) return;
        CancelRead();
        stale = true;
        Error = "Reading stopped. Choose Refresh to read the threads again.";
        Phase = DebugThreadsPhase.Failed;
    }

    private async Task ReadAsync()
    {
        CancelRead();
        var cancellation = reading = new CancellationTokenSource();
        var token = cancellation.Token;
        Error = "";
        ProgressText = "Reading threads…";
        Phase = DebugThreadsPhase.Reading;
        try
        {
            var read = await source.ReadAsync(MaxThreads, MaxFrames, (index, count) =>
            {
                if (!token.IsCancellationRequested) ProgressText = $"Reading {index} of {count} threads";
            }, token);
            if (token.IsCancellationRequested) return;
            Apply(read);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            // The program ran on while it was read: the state change that follows says so.
            if (!source.IsStopped)
            {
                ShowNotStopped();
                return;
            }
            stale = true;
            Error = "The threads could not be read: " + ex.Message + " Choose Refresh to try again.";
            Phase = DebugThreadsPhase.Failed;
        }
        finally
        {
            if (ReferenceEquals(reading, cancellation))
            {
                reading = null;
                cancellation.Dispose();
            }
        }
    }

    private void CancelRead()
    {
        if (reading is not { } cancellation) return;
        reading = null;
        cancellation.Cancel();
        cancellation.Dispose();
    }

    private void Apply(DebugThreadsSnapshot read)
    {
        snapshot = read;
        stale = false;
        infos = DebugThreadsGrouping.Analyze(read, host.SolutionDirectory);
        Summary = DebugThreadsSummary.Describe(infos);
        CountText = read.TotalThreads > read.Threads.Count ? $"Showing the first {read.Threads.Count} of {read.TotalThreads} threads" : Plural(read.Threads.Count, "thread");
        Phase = DebugThreadsPhase.Ready;
        RefreshRows();
        RefreshTree();
    }

    private void OnStateChanged()
    {
        if (!IsOpen)
        {
            stale = true;
            return;
        }
        if (source.IsStopped)
        {
            _ = ReadAsync();
            return;
        }
        ShowNotStopped();
    }

    private void ShowNotStopped()
    {
        CancelRead();
        snapshot = null;
        infos = [];
        stale = true;
        Summary = "";
        CountText = "";
        Rows.Clear();
        SelectedRow = null;
        Nodes = [];
        Phase = source.IsActive ? DebugThreadsPhase.Running : DebugThreadsPhase.Ended;
        OnPropertyChanged(nameof(IsEmpty));
    }

    private int CurrentThreadId => snapshot?.CurrentThreadId ?? 0;

    private void RefreshRows()
    {
        if (snapshot is null) return;
        var selected = SelectedRow?.Id;
        var groups = DebugThreadsGrouping.Group(infos.Where(info => DebugThreadsGrouping.Matches(info, Filter, HideForeign)), GroupBy);
        Rows.ReplaceAll(groups.SelectMany(group => group.Threads.Select(info =>
            new DebugThreadsRow(info, group.Title.Length == 0 ? "" : $"{group.Title} · {Plural(group.Threads.Count, "thread")}", info.Id == CurrentThreadId))));
        SelectedRow = Rows.FirstOrDefault(row => row.Id == selected) ?? Rows.FirstOrDefault(row => row.IsCurrent) ?? Rows.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void RefreshTree() => Nodes = snapshot is null ? [] : [.. DebugThreadsTree.Build(snapshot.Threads, CurrentThreadId).Select(node => new DebugThreadsNodeRow(node, CurrentThreadId, ShowRuntimeFrames))];

    /// <summary>Makes the row's thread the debugger's current one and goes to its top frame with source (Enter or a double-click).</summary>
    [RelayCommand]
    private Task SwitchToThreadAsync(DebugThreadsRow? row)
    {
        row ??= SelectedRow;
        if (row is null) return Task.CompletedTask;
        return SelectAsync(row.Id, row.Info.TopFrameIndex, row.Info.TopFrame);
    }

    /// <summary>Goes to a frame of the selected thread's stack.</summary>
    [RelayCommand]
    private Task GoToFrameAsync(DebugThreadsFrameRow? frame) => frame is null ? Task.CompletedTask : SelectAsync(frame.ThreadId, frame.Index, frame.Frame);

    /// <summary>Goes to a frame of the Stacks tab, selecting the thread it belongs to: the current thread when it runs there.</summary>
    [RelayCommand]
    private Task GoToStackFrameAsync(DebugThreadsLineRow? line) =>
        line is { Target: { } target, Line.Frame: { } frame } ? SelectAsync(target.ThreadId, target.FrameIndex, frame.Frame) : Task.CompletedTask;

    private async Task SelectAsync(int threadId, int frameIndex, DebugThreadsFrame? frame)
    {
        if (!HasLists) return;
        bool shown;
        try
        {
            shown = await source.SelectFrameAsync(threadId, frameIndex, CancellationToken.None);
        }
        // The program ran on, the thread ended, or the debugger did not answer: the view stays as it is and says why.
        catch (Exception ex)
        {
            host.ShowStatus(ex.Message);
            return;
        }
        if (snapshot is { } current && current.CurrentThreadId != threadId)
        {
            snapshot = current with { CurrentThreadId = threadId };
            foreach (var row in Rows) row.IsCurrent = row.Id == threadId;
            RefreshTree();
        }
        var title = infos.FirstOrDefault(info => info.Id == threadId)?.Thread.Title ?? $"Thread {threadId}";
        if (frame is { HasSource: true })
        {
            // The editor behind the view shows the frame now. The debugger opens it only when its selection changes; for the frame it
            // already had selected, another document may be in front since, so the frame is opened here.
            if (!shown)
            {
                try
                {
                    await host.ShowSourceAsync(frame.Path!, frame.Line);
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    host.ShowStatus(ex.Message);
                    return;
                }
            }
            host.ShowStatus($"{title} · {frame.ShortName} · {frame.Location}");
            Close();
        }
        else host.ShowStatus($"{title} is the current thread. {(frame is null ? "It has no frames." : "Its frame has no source to show.")}");
    }

    /// <summary>Copies every thread read, filtered or not, with its stack as plain text.</summary>
    [RelayCommand]
    private void CopyAllStacks()
    {
        if (snapshot is null || !HasLists) return;
        var text = DebugThreadsReport.Write(infos, CurrentThreadId, snapshot.TotalThreads, Summary);
        host.ShowStatus(clipboard.TrySetText(text) ? $"Copied the stacks of {Plural(infos.Count, "thread")}" : "The clipboard is in use by another program. Try again.");
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
