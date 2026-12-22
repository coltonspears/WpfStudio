using System.Text;

namespace WpfStudio.Core.Debugging.DebugThreads;

/// <summary>
/// Reads the method names a debugger gives frames. They come as <c>System.Threading.Monitor.Enter(object)</c>, sometimes
/// after a module (<c>System.Private.CoreLib.dll!</c>), with generic arguments, nested types written with <c>+</c>,
/// and compiler-made names for async methods and lambdas. The rules compare the plain <c>Namespace.Type.Method</c>.
/// </summary>
public static class DebugThreadsFrameNames
{
    /// <summary>The name without module, parameters and generic arguments, with nested types joined by dots.</summary>
    public static string Normalize(string name)
    {
        var text = name.Trim();
        if (IsPlaceholder(text)) return text;
        var paren = text.IndexOf('(', StringComparison.Ordinal);
        var bang = text.IndexOf('!', StringComparison.Ordinal);
        if (bang >= 0 && (paren < 0 || bang < paren))
        {
            text = text[(bang + 1)..];
            paren = text.IndexOf('(', StringComparison.Ordinal);
        }
        if (paren >= 0) text = text[..paren];
        var plain = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            if (c == '`')
            {
                while (index + 1 < text.Length && char.IsAsciiDigit(text[index + 1])) index++;
                if (index + 1 < text.Length && text[index + 1] == '[') index = SkipBalanced(text, index + 1, '[', ']');
            }
            // Generic arguments follow a name; a compiler-made name such as <LoadAsync>d__5 follows a dot or starts the text.
            else if (c == '<' && plain.Length > 0 && (char.IsLetterOrDigit(plain[^1]) || plain[^1] == '_')) index = SkipBalanced(text, index, '<', '>');
            else plain.Append(c == '+' ? '.' : c);
        }
        return plain.ToString().Trim();
    }

    /// <summary><c>[Native Frames]</c>, <c>[External Code]</c> and the like: a stand-in for frames the debugger does not name.</summary>
    public static bool IsPlaceholder(string name) => name.TrimStart().StartsWith('[');

    /// <summary>The type part of a normalized name and its method: <c>System.Threading.Monitor</c> and <c>Enter</c>.</summary>
    public static (string Type, string Method) Split(string normalized)
    {
        // Constructors keep their dot: Orders..ctor is the type Orders and the method .ctor.
        var constructor = normalized.LastIndexOf("..", StringComparison.Ordinal);
        if (constructor > 0 && constructor + 2 < normalized.Length && normalized.IndexOf('.', constructor + 2) < 0) return (normalized[..constructor], normalized[(constructor + 1)..]);
        var dot = normalized.LastIndexOf('.');
        return dot < 0 ? ("", normalized) : (normalized[..dot], normalized[(dot + 1)..]);
    }

    /// <summary>
    /// True when <paramref name="normalized"/> is the method a rule names. <paramref name="rule"/> is
    /// <c>Namespace.Type.Method</c>, where a method ending in <c>*</c> matches every method that starts so. The type must be the
    /// rule's type, or that type's name without the namespace: a user's own <c>Monitor</c> class elsewhere does not match.
    /// </summary>
    public static bool Matches(string normalized, string rule)
    {
        var (ruleType, ruleMethod) = Split(rule);
        var (type, method) = Split(normalized);
        return Matches(type, method, ruleType, ruleMethod);
    }

    internal static bool Matches(string type, string method, string ruleType, string ruleMethod)
    {
        if (type.Length == 0) return false;
        var methodMatches = ruleMethod.EndsWith('*') ? method.StartsWith(ruleMethod[..^1], StringComparison.Ordinal) : method == ruleMethod;
        // Also without its namespace: Monitor, or PortableThreadPool.WorkerThread for a nested type.
        return methodMatches && (type == ruleType || (ruleType.Length > type.Length && ruleType.EndsWith(type, StringComparison.Ordinal) && ruleType[^(type.Length + 1)] == '.'));
    }

    /// <summary>The text after the last dot: the type's own name, which the rule indexes are keyed by.</summary>
    internal static string LastSegment(string type) => type[(type.LastIndexOf('.') + 1)..];

    /// <summary>The type and method for sentences: <c>OrdersViewModel.Load</c>, also for an async method's state machine or a lambda.</summary>
    public static string Short(string name)
    {
        var normalized = Normalize(name);
        if (IsPlaceholder(normalized) || normalized.Length == 0) return normalized.Length == 0 ? name.Trim() : normalized;
        var (type, method) = Split(normalized);
        var segments = type.Length == 0 ? new List<string>() : [.. type.Split('.')];
        // Ns.OrdersViewModel.<LoadAsync>d__5.MoveNext is OrdersViewModel.LoadAsync.
        if (segments.Count > 0 && CompilerName(segments[^1]) is { } stateMachine && segments[^1].Contains(">d__", StringComparison.Ordinal))
        {
            method = stateMachine;
            segments.RemoveAt(segments.Count - 1);
        }
        // A lambda <Load>b__0_0 or local function <Load>g__Helper|0_0, in the type itself or in a <>c class of it.
        else if (CompilerName(method) is { } outer)
        {
            var local = method.IndexOf(">g__", StringComparison.Ordinal);
            method = local >= 0 ? method[(local + 4)..].Split('|')[0] : outer;
        }
        while (segments.Count > 0 && segments[^1].StartsWith("<>", StringComparison.Ordinal)) segments.RemoveAt(segments.Count - 1);
        return segments.Count == 0 ? method : segments[^1] + "." + method;
    }

    /// <summary>Frames that only carry work from one place to another: the async machinery, the thread pool's loop, execution contexts.</summary>
    public static bool IsRuntimePlumbing(DebugThreadsFrame frame)
    {
        if (frame.HasSource) return false;
        var normalized = Normalize(frame.Name);
        foreach (var prefix in PlumbingPrefixes) if (normalized.StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }

    private static readonly string[] PlumbingPrefixes =
    [
        "System.Runtime.CompilerServices.", "System.Threading.ExecutionContext.", "System.Threading.ThreadPoolWorkQueue.", "System.Threading.ThreadPoolTypedWorkItemQueue.",
        "System.Threading.Tasks.Task.Execute", "System.Threading.Tasks.Task.InnerInvoke", "System.Threading.Tasks.Task.RunContinuations", "System.Threading.Tasks.Task.FinishContinuations",
        "System.Threading.Tasks.Task.TrySetResult", "System.Threading.Tasks.Task.FinishSlow", "System.Threading.Tasks.Task.Finish", "System.Threading.Tasks.Task.ExecuteWithThreadLocal",
        "System.Threading.Tasks.AwaitTaskContinuation.", "System.Threading.Tasks.TaskContinuation.", "System.Threading.Tasks.ContinuationTaskFromTask.", "System.Threading.Tasks.ContinuationResultTaskFromTask.",
        "System.Threading.Tasks.SynchronizationContextAwaitTaskContinuation.", "System.Threading.Tasks.TaskScheduler.TryExecuteTask", "System.Threading.Tasks.ThreadPoolTaskScheduler.",
        "System.Threading.Tasks.Task.ExecuteEntry", "System.Threading.PortableThreadPool.WorkerThread.", "System.Threading.Thread.StartCallback", "System.Threading.Thread.StartCore",
        "System.Threading.Thread.StartHelper.", "System.Threading.QueueUserWorkItemCallback", "System.Threading._ThreadPoolWaitCallback.", "System.Threading.TimerQueueTimer.",
        "System.Windows.Threading.ExceptionWrapper.", "MS.Internal.Threading.ExceptionFilterHelper.", "System.Windows.Threading.DispatcherOperation.Invoke",
        "System.Windows.Threading.Dispatcher.WrappedInvoke", "System.Windows.Threading.Dispatcher.LegacyInvokeImpl", "System.Windows.Threading.Dispatcher.ProcessQueue",
        "System.Windows.Threading.Dispatcher.WndProcHook", "MS.Win32.HwndWrapper.", "MS.Win32.HwndSubclass.", "System.Windows.Threading.DispatcherOperation.InvokeImpl",
    ];

    /// <summary>The X of a compiler-made name such as <c>&lt;X&gt;d__5</c>; null for an ordinary name.</summary>
    private static string? CompilerName(string segment)
    {
        if (!segment.StartsWith('<')) return null;
        var close = segment.IndexOf('>', StringComparison.Ordinal);
        return close > 1 ? segment[1..close] : null;
    }

    private static int SkipBalanced(string text, int start, char open, char close)
    {
        var depth = 0;
        for (var index = start; index < text.Length; index++)
        {
            if (text[index] == open) depth++;
            else if (text[index] == close && --depth == 0) return index;
        }
        return text.Length - 1;
    }
}

/// <summary>
/// Rules looked up by the name of their type, so that each frame is compared with the few rules for its own type: a snapshot
/// of 200 threads of 100 frames is read against every rule set several times.
/// </summary>
internal sealed class DebugThreadsRuleIndex<T>
{
    private readonly Dictionary<string, List<(string Type, string Method, T Value)>> byType = new(StringComparer.Ordinal);

    public DebugThreadsRuleIndex(IEnumerable<(string Rule, T Value)> rules)
    {
        foreach (var (rule, value) in rules)
        {
            var (type, method) = DebugThreadsFrameNames.Split(rule);
            var key = DebugThreadsFrameNames.LastSegment(type);
            if (!byType.TryGetValue(key, out var list)) byType.Add(key, list = []);
            list.Add((type, method, value));
        }
    }

    /// <summary>The first rule, in the order given, that names the method of <paramref name="name"/>.</summary>
    public bool TryFind(DebugThreadsName name, out T value)
    {
        if (name.Type.Length > 0 && byType.TryGetValue(DebugThreadsFrameNames.LastSegment(name.Type), out var list))
            foreach (var (type, method, candidate) in list)
                if (DebugThreadsFrameNames.Matches(name.Type, name.Method, type, method))
                {
                    value = candidate;
                    return true;
                }
        value = default!;
        return false;
    }

    public bool Contains(DebugThreadsName name) => TryFind(name, out _);
}

/// <summary>A frame's normalized name, split once into its type and method.</summary>
internal readonly record struct DebugThreadsName(string Normalized, string Type, string Method)
{
    public static DebugThreadsName Of(string frameName)
    {
        var normalized = DebugThreadsFrameNames.Normalize(frameName);
        var (type, method) = DebugThreadsFrameNames.Split(normalized);
        return new(normalized, type, method);
    }

    public bool IsPlaceholder => DebugThreadsFrameNames.IsPlaceholder(Normalized);
}
