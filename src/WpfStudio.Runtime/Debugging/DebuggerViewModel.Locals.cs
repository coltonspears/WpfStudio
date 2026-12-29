using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace WpfStudio.Runtime.Debugging;

/// <summary>The values of the selected frame, which stay in their rows from one stop to the next.</summary>
public sealed partial class DebuggerViewModel
{
    // A step takes less, and hiding the values for that long would only make the list flicker.
    private static readonly TimeSpan RunningBeforeLocalsGo = TimeSpan.FromMilliseconds(300);

    /// <summary>A method call on a thread's stack: the same one as long as the calls below it are.</summary>
    private readonly record struct FramePlace(int Thread, string Method, int Depth);

    // The rows of calls that are still running but not shown, as the caller's while stepping through what it calls.
    private readonly Dictionary<FramePlace, IReadOnlyList<DebugVariableViewModel>> keptLocals = [];
    private FramePlace? shownLocals;

    private FramePlace PlaceOf(DebugFrame frame) => new(threadId, frame.Name, Frames.Count - Frames.IndexOf(frame));

    private void ShowLocals(FramePlace place, IReadOnlyList<DebugVariableViewModel> values)
    {
        if (shownLocals != place)
        {
            KeepLocals();
            foreach (var row in keptLocals.GetValueOrDefault(place) ?? []) Locals.Add(row);
            shownLocals = place;
        }
        DebugValueRows.Show(Locals, values);
    }

    /// <summary>Takes the rows out of view, to be shown again with the call they belong to.</summary>
    private void KeepLocals()
    {
        if (shownLocals is { } place) keptLocals[place] = [.. Locals];
        shownLocals = null;
        Locals.Clear();
    }

    private void ForgetLocals()
    {
        keptLocals.Clear();
        shownLocals = null;
        Locals.Clear();
    }

    /// <summary>Forgets the calls of the current thread that have returned: another call of the same method starts anew.</summary>
    private void ForgetReturnedCalls()
    {
        var running = Frames.Select(PlaceOf).ToHashSet();
        if (shownLocals is { } shown && shown.Thread == threadId && !running.Contains(shown))
        {
            shownLocals = null;
            Locals.Clear();
        }
        foreach (var place in keptLocals.Keys.Where(place => place.Thread == threadId && !running.Contains(place)).ToArray()) keptLocals.Remove(place);
    }

    private async Task HideLocalsOfRunningProgramAsync()
    {
        int shown = pauses;
        await Task.Delay(RunningBeforeLocalsGo);
        if (!IsStopped && shown == pauses) KeepLocals();
    }

    /// <summary>Takes one expression off the watches.</summary>
    [RelayCommand]
    private Task RemoveWatchAsync(DebugVariableViewModel? watch) => GuardAsync(async () =>
    {
        if (watch is null || !Watches.Remove(watch)) return;
        store.WatchExpressions.Remove(watch.Name);
        await store.SaveAsync();
        // A refresh that is under way still has the expression.
        if (IsStopped && SelectedFrame is { } frame) await RefreshWatchesAsync(frame.Id);
    });

    /// <summary>Puts a value or an expression on the clipboard.</summary>
    [RelayCommand]
    private void Copy(string? text)
    {
        if (!string.IsNullOrEmpty(text)) messenger.Send(new DebuggerCopyMessage(text));
    }

    /// <summary>Watches the value of a row.</summary>
    [RelayCommand]
    private Task WatchValueAsync(DebugVariableViewModel? row) =>
        row is null or { ReadAt: < 0 } ? Task.CompletedTask : AddWatchAsync(row.EvaluateName is { Length: > 0 } expression ? expression : row.Name);
}
