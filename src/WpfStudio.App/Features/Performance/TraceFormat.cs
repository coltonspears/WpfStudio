using System.Globalization;
using WpfStudio.App.Features.Profiling;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.App.Features.Performance;

/// <summary>How the performance workbench writes durations, sizes, shares and method names.</summary>
public static class TraceFormat
{
    private static readonly CultureInfo Culture = CultureInfo.CurrentCulture;

    /// <summary>A duration at the precision a reader can use: 0.42 ms, 18 ms, 1.24 s, 2 min 05 s.</summary>
    public static string Ms(double ms)
    {
        var size = Math.Abs(ms);
        return size < 0.005 ? "0 ms" : size < 10 ? ms.ToString("0.##", Culture) + " ms" : size < 1000 ? ms.ToString("0", Culture) + " ms"
            : size < 60_000 ? (ms / 1000).ToString("0.00", Culture) + " s" : $"{(int)(ms / 60_000)} min {(int)(size % 60_000 / 1000):00} s";
    }

    /// <summary>A position on the trace's time axis.</summary>
    public static string Time(double ms) => (ms / 1000).ToString("0.000", Culture) + " s";

    /// <summary>A value in the unit a stack view reports: ms, bytes or count.</summary>
    public static string Value(double value, string unit) => unit switch
    {
        "bytes" => MemorySize.Format((long)value),
        "count" => value.ToString("N0", Culture),
        _ => Ms(value),
    };

    public static string Signed(double value, string unit) => (value > 0 ? "+" : value < 0 ? "−" : "") + Value(Math.Abs(value), unit);

    /// <param name="share">0 to 1.</param>
    public static string Percent(double share) => share <= 0 ? "0%" : share < 0.001 ? "<0.1%" : (share * 100).ToString(share < 0.1 ? "0.0" : "0", Culture) + "%";

    public static string Count(long value) => value.ToString("N0", Culture);

    public static string State(TraceThreadState state) => state switch
    {
        TraceThreadState.Running => "Running", TraceThreadState.Native => "Native code", TraceThreadState.Waiting => "Waiting", TraceThreadState.Lock => "Lock",
        TraceThreadState.Sleep => "Sleep", TraceThreadState.Io => "I/O", TraceThreadState.BlockedOnTask => "Blocked on a task", TraceThreadState.Idle => "Idle", _ => state.ToString(),
    };

    public static string Kind(TraceEventKind kind) => kind switch
    {
        TraceEventKind.GarbageCollection => "GC", TraceEventKind.Exception => "Exception", TraceEventKind.Contention => "Lock wait", TraceEventKind.Jit => "JIT",
        TraceEventKind.Allocation => "Allocation", TraceEventKind.Span => "Span", TraceEventKind.Custom => "Event", TraceEventKind.ThreadPool => "Thread pool",
        TraceEventKind.UiFreeze => "UI freeze", _ => kind.ToString(),
    };

    /// <summary>
    /// Splits <c>Namespace.Type.Method(args)</c> into <c>Type.Method</c> and the rest. Dots inside generic arguments and
    /// parameter lists do not count, and a name without a type stays whole.
    /// </summary>
    public static (string Short, string Namespace, string Simple) Name(string method)
    {
        int end = method.IndexOf('(');
        string head = end < 0 ? method : method[..end];
        int last = LastDot(head, head.Length);
        if (last <= 0) return (method, "", head);
        int previous = LastDot(head, last);
        string simple = head[(last + 1)..];
        return (method[(previous + 1)..], previous <= 0 ? "" : head[..previous], simple);
    }

    private static readonly string[] Accessors = ["get_", "set_", "add_", "remove_", "init_"];

    /// <summary>
    /// The declaration to look for in source for a method named as a trace names it: its type and member, without
    /// namespace, generic arguments or accessor prefix. A lambda or an async method already carries the name of the
    /// method it was written in; a local function is found by the method around it, a constructor by its type. The
    /// member is empty for a frame that is not a method, such as native code without a name.
    /// </summary>
    public static (string Type, string Member) Declaration(string method)
    {
        if (method.StartsWith('[')) return ("", "");
        int end = method.IndexOf('(');
        string head = end < 0 ? method : method[..end];
        int last = LastDot(head, head.Length);
        if (method.EndsWith(" [local]", StringComparison.Ordinal) && last > 0)
        {
            head = head[..last];
            last = LastDot(head, head.Length);
        }
        if (last <= 0) return ("", Bare(head));
        string member = head[(last + 1)..], type = head[(LastDot(head, last) + 1)..last];
        type = Bare(type[(type.LastIndexOf('+') + 1)..]);
        if (member is ".ctor" or ".cctor") return (type, type);
        foreach (string accessor in Accessors) if (member.StartsWith(accessor, StringComparison.Ordinal))
        {
            member = member[accessor.Length..];
            break;
        }
        return (type, Bare(member));
    }

    // Without generic arguments or arity: List<T> and List`1 are both List.
    private static string Bare(string name)
    {
        int cut = name.IndexOfAny(['<', '`', '[']);
        return cut > 0 ? name[..cut] : name;
    }

    // The last dot before 'before' that is not inside <...> or [...].
    private static int LastDot(string text, int before)
    {
        int depth = 0;
        for (int i = before - 1; i >= 0; i--)
        {
            char c = text[i];
            if (c is '>' or ']') depth++;
            else if (c is '<' or '[') depth = Math.Max(0, depth - 1);
            else if (c == '.' && depth == 0 && i > 0 && text[i - 1] != '.') return i;
        }
        return -1;
    }
}
