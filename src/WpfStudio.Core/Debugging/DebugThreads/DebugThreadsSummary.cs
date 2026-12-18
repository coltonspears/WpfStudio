namespace WpfStudio.Core.Debugging.DebugThreads;

/// <summary>
/// One or two sentences for the top of the threads view, written only when the pattern is clear: a blocked UI thread, a
/// possible deadlock between the UI thread and threads waiting for it, several threads waiting for locks. It names a possible
/// deadlock only when both sides are seen, and never a proven one: the debugger does not show what the UI thread's wait
/// depends on (the task or lock may finish without the waiting threads), nor who holds a lock.
/// </summary>
public static class DebugThreadsSummary
{
    /// <summary>The summary, or an empty string when nothing stands out.</summary>
    public static string Describe(IReadOnlyList<DebugThreadsInfo> threads)
    {
        var sentences = new List<string>();
        var waitingForUi = threads.Where(thread => thread.Hint.Activity == DebugThreadsActivity.WaitingForUiThread).ToList();
        var ui = UiThread(threads, waitingForUi.Count > 0);
        if (ui is not null && ui.Hint.IsBlocked && ui.Hint.Activity != DebugThreadsActivity.WaitingForUiThread)
        {
            var others = waitingForUi.Count(thread => thread.Id != ui.Id);
            var where = ui.CallerFrame is { } caller ? $" (in `{caller.ShortName}`)" : "";
            var how = ui.Hint.Activity switch
            {
                DebugThreadsActivity.WaitingForTask => "waiting for a task",
                DebugThreadsActivity.Sleeping or DebugThreadsActivity.ReadingOrWriting => $"in `{ui.DecidingFrame?.ShortName}`",
                _ => DebugThreadsRules.Describe(ui.Hint.Activity),
            };
            var synchronousWait = ui.Hint.Activity is DebugThreadsActivity.WaitingForTask or DebugThreadsActivity.WaitingForLock or DebugThreadsActivity.WaitingForSignal or DebugThreadsActivity.WaitingForThread;
            sentences.Add(synchronousWait && others > 0
                ? $"The UI thread is blocked {how}{where} while {Threads(others)} {(others == 1 ? "waits" : "wait")} for the UI thread: a possible deadlock, not proven, as the debugger does not show what the UI thread waits on."
                : $"The UI thread is blocked {how}{where}.");
        }
        var locked = threads.Count(thread => thread.Hint.Activity == DebugThreadsActivity.WaitingForLock);
        if (locked >= 2) sentences.Add($"{Threads(locked)} wait for a lock.");
        return string.Join(" ", sentences);
    }

    /// <summary>
    /// The thread running the dispatcher. A stack too deep to read to its bottom hides the dispatcher, so when some thread
    /// waits for the UI thread and none is seen, the main thread stands in for it.
    /// </summary>
    public static DebugThreadsInfo? UiThread(IReadOnlyList<DebugThreadsInfo> threads, bool someoneWaitsForIt = false) =>
        threads.FirstOrDefault(thread => thread.Kind == DebugThreadsKind.Ui) ?? (someoneWaitsForIt ? threads.FirstOrDefault(thread => thread.Kind == DebugThreadsKind.Main) : null);

    private static string Threads(int count) => count == 1 ? "1 thread" : $"{count} threads";
}
