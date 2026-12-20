namespace WpfStudio.Core.Debugging.DebugThreads;

/// <summary>
/// Decides what a thread is. The runtime names its own threads (".NET TP Worker", ".NET Finalizer", ".NET Timer"), and the
/// bottom of a stack says the rest: a thread that runs a dispatcher is a UI thread, one that started in <c>Main</c> is the main thread.
/// </summary>
public static class DebugThreadsKinds
{
    public static DebugThreadsKind Decide(DebugThreadsThread thread)
    {
        var name = thread.Name.Trim();
        var frames = thread.Frames.Select(frame => DebugThreadsName.Of(frame.Name)).ToArray();
        var kinds = frames.Select(frame => KindFrames.TryFind(frame, out var kind) ? kind : (DebugThreadsKind?)null).OfType<DebugThreadsKind>().ToHashSet();
        if (kinds.Contains(DebugThreadsKind.Ui)) return DebugThreadsKind.Ui;
        if (name.Contains("Finalizer", StringComparison.OrdinalIgnoreCase) || kinds.Contains(DebugThreadsKind.Finalizer)) return DebugThreadsKind.Finalizer;
        if (name.StartsWith(".NET Timer", StringComparison.OrdinalIgnoreCase) || kinds.Contains(DebugThreadsKind.Timer)) return DebugThreadsKind.Timer;
        if (PoolNames.Any(pool => name.StartsWith(pool, StringComparison.OrdinalIgnoreCase)) || kinds.Contains(DebugThreadsKind.PoolWorker)) return DebugThreadsKind.PoolWorker;
        if (name.Equals("Main Thread", StringComparison.OrdinalIgnoreCase) || StartedInMain(frames)) return DebugThreadsKind.Main;
        return HasMeaningfulName(name) ? DebugThreadsKind.Named : DebugThreadsKind.Other;
    }

    public static string Describe(DebugThreadsKind kind) => kind switch
    {
        DebugThreadsKind.Ui => "UI thread",
        DebugThreadsKind.Main => "Main thread",
        DebugThreadsKind.PoolWorker => "Pool worker",
        DebugThreadsKind.Finalizer => "Finalizer",
        DebugThreadsKind.Timer => "Timer",
        DebugThreadsKind.Named => "Named",
        _ => "Other",
    };

    /// <summary>False for an empty name and for the stand-ins debuggers show for a thread without one, such as "&lt;No Name&gt;".</summary>
    public static bool HasMeaningfulName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length > 0 && !trimmed.StartsWith('<') && !trimmed.StartsWith('[');
    }

    /// <summary>The bottom managed frame is a <c>Main</c> method, including the one top-level statements make.</summary>
    private static bool StartedInMain(DebugThreadsName[] frames) => frames.LastOrDefault(frame => !frame.IsPlaceholder).Method is "Main" or "<Main>$";

    private static readonly string[] PoolNames = [".NET TP Worker", ".NET ThreadPool Worker", ".NET TP Gate", ".NET ThreadPool Gate", ".NET TP IO", ".NET ThreadPool IO", ".NET TP Wait", ".NET ThreadPool Wait"];
    private static readonly string[] FinalizerFrames = ["System.GC.RunFinalizers", "System.Runtime.InteropServices.ComWrappers.CallFinalizer*"];
    private static readonly string[] TimerFrames = ["System.Threading.TimerQueue.TimerThread"];

    private static readonly DebugThreadsRuleIndex<DebugThreadsKind> KindFrames = new([
        .. DebugThreadsRules.MessageLoopFrames.Select(rule => (rule, DebugThreadsKind.Ui)), .. FinalizerFrames.Select(rule => (rule, DebugThreadsKind.Finalizer)),
        .. TimerFrames.Select(rule => (rule, DebugThreadsKind.Timer)), .. DebugThreadsRules.PoolParkFrames.Concat(DebugThreadsRules.WorkItemFrames).Select(rule => (rule, DebugThreadsKind.PoolWorker))]);
}
