using System.Text;

namespace WpfStudio.Workspace.Coverage;

/// <summary>
/// Turns the names in a report into the names in the source. The collectors write them differently: coverlet nests with a slash and writes a
/// generic type as <c>Box`1</c>, the Microsoft collector nests with a dot and writes <c>Box&lt;T&gt;</c>. Both name the classes the compiler
/// makes for lambdas, iterators and async methods (<c>&lt;Run&gt;d__3</c>, <c>&lt;&gt;c</c>) and their methods (<c>MoveNext</c>,
/// <c>&lt;Run&gt;b__2_0</c>), which belong to the method they are written in.
/// </summary>
public static class CoverageNames
{
    /// <param name="Namespace">What comes before the outermost type. A report that nests with a dot cannot tell it from an outer type; the merge sorts that out.</param>
    /// <param name="Name">The type as it is shown, nested types after a dot.</param>
    /// <param name="Key">The type without its generic parameters, which the collectors write in ways that do not agree.</param>
    /// <param name="GeneratedFor">For a class the compiler made, the method it was made for, or empty when it does not say (a lambda cache).</param>
    public readonly record struct TypeName(string Namespace, string Name, string Key, string? GeneratedFor);

    public static TypeName ParseType(string className)
    {
        var segments = Split(className);
        int generated = segments.FindIndex(segment => segment.Text.StartsWith('<'));
        var owner = generated < 0 ? segments : segments[..generated];
        string? generatedFor = generated < 0 ? null : Inner(segments[generated].Text);
        if (owner.Count == 0) return new("", className, className, generatedFor);
        // A slash or a plus says where nesting starts; without one, the last name is the type.
        int nested = owner.FindIndex(segment => segment.IsNested);
        int outer = nested > 0 ? nested - 1 : owner.Count - 1;
        var ns = string.Join('.', owner[..outer].Select(segment => segment.Text));
        var types = owner[outer..].Select(segment => segment.Text).ToArray();
        var name = string.Join('.', types.Select(Display));
        return new(ns, name, (ns.Length == 0 ? "" : ns + ".") + string.Join('.', types.Select(Bare)), generatedFor);
    }

    /// <summary>
    /// The method a report's method belongs to, and whether the compiler made it. <paramref name="generatedFor"/> comes from
    /// <see cref="ParseType"/> of its class.
    /// </summary>
    public static (string Name, bool IsGenerated) ParseMethod(string method, string? generatedFor)
    {
        // <Run>b__2_0 is a lambda in Run, <Run>g__Local|2_0 a local function in it.
        if (method.StartsWith('<') && Inner(method) is { Length: > 0 } inner) return (inner, true);
        if (generatedFor is { Length: > 0 }) return (generatedFor, true);
        return (method, generatedFor is not null);
    }

    /// <summary>Box`2 as Box&lt;,&gt;; Box&lt;T&gt; as it is.</summary>
    private static string Display(string segment)
    {
        int tick = segment.IndexOf('`');
        if (tick < 0) return segment;
        return int.TryParse(segment.AsSpan(tick + 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var arity) && arity > 0
            ? segment[..tick] + "<" + new string(',', arity - 1) + ">" : segment[..tick];
    }

    private static string Bare(string segment)
    {
        int end = segment.IndexOfAny(['`', '<']);
        return end < 0 ? segment : segment[..end];
    }

    /// <summary>What stands between the first angle bracket and the one that closes it: Run in &lt;Run&gt;d__3.</summary>
    private static string? Inner(string text)
    {
        if (!text.StartsWith('<')) return null;
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '<') depth++;
            else if (text[i] == '>' && --depth == 0) return text[1..i];
        }
        return null;
    }

    private readonly record struct Segment(string Text, bool IsNested);

    /// <summary>Splits at dots, slashes and pluses outside angle brackets, which can hold dots of their own (Box&lt;System.String&gt;).</summary>
    private static List<Segment> Split(string name)
    {
        var segments = new List<Segment>();
        var current = new StringBuilder();
        int depth = 0;
        bool nested = false;
        foreach (char c in name)
        {
            if (c == '<') depth++;
            else if (c == '>') depth = Math.Max(0, depth - 1);
            if (depth == 0 && c is '.' or '/' or '+' && current.Length > 0)
            {
                segments.Add(new(current.ToString(), nested));
                current.Clear();
                nested = c != '.';
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) segments.Add(new(current.ToString(), nested));
        return segments;
    }
}
