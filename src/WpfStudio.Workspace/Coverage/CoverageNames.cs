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
    /// <param name="Key">
    /// The type with the number of its generic parameters (Box`1), which the collectors write in ways that do not agree. Box, Box&lt;T&gt;
    /// and Box&lt;T1, T2&gt; are three types.
    /// </param>
    /// <param name="GeneratedFor">For a class the compiler made, the method it was made for, or empty when it does not say (a lambda cache).</param>
    /// <param name="OuterArityAtMost">
    /// Set when the Microsoft collector writes the type a compiler-made class is in without its generic parameters (Box.&lt;&gt;c&lt;T&gt;):
    /// the made class carries them, with those of a generic method, so the type has at most that many. <paramref name="Key"/> then has none.
    /// </param>
    public readonly record struct TypeName(string Namespace, string Name, string Key, string? GeneratedFor, int? OuterArityAtMost = null);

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
        int? atMost = generated >= 0 && !segments[generated].IsNested && Arity(types[^1]) == 0 && Arity(segments[generated].Text) is var made and > 0 ? made : null;
        return new(ns, name, (ns.Length == 0 ? "" : ns + ".") + string.Join('.', types.Select(Bare)), generatedFor, atMost);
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

    /// <summary>The class the compiler made, as both collectors write it: &lt;Run&gt;d__3 of Shop.Calc/&lt;Run&gt;d__3`1 and Shop.Calc.&lt;Run&gt;d__3&lt;T&gt;.</summary>
    public static string MadeClass(string className)
    {
        var segments = Split(className);
        int generated = segments.FindIndex(segment => segment.Text.StartsWith('<'));
        if (generated < 0) return "";
        var text = string.Join('.', segments[generated..].Select(segment => segment.Text));
        int start = Inner(text) is { } inner ? inner.Length + 2 : 0;
        int end = text.IndexOfAny(['`', '<'], start);
        return end < 0 ? text : text[..end];
    }

    /// <summary>Box`2 as Box&lt;,&gt;; Box&lt;T&gt; as it is.</summary>
    private static string Display(string segment)
    {
        int tick = segment.IndexOf('`');
        if (tick < 0) return segment;
        return int.TryParse(segment.AsSpan(tick + 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var arity) && arity > 0
            ? segment[..tick] + "<" + new string(',', arity - 1) + ">" : segment[..tick];
    }

    /// <summary>Box`1 and Box&lt;T&gt; as Box`1, Box as it is.</summary>
    private static string Bare(string segment)
    {
        int end = segment.IndexOfAny(['`', '<']);
        if (end < 0) return segment;
        int arity = Arity(segment);
        return arity == 0 ? segment[..end] : segment[..end] + "`" + arity.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The number of generic parameters of Box`2, Box&lt;T1, T2&gt; or &lt;&gt;c&lt;T&gt;; the name of a made class in angle brackets does not count.</summary>
    private static int Arity(string segment)
    {
        int start = segment.StartsWith('<') && Inner(segment) is { } inner ? inner.Length + 2 : 0;
        int tick = segment.IndexOf('`', start);
        if (tick >= 0)
            return int.TryParse(segment.AsSpan(tick + 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var arity) && arity > 0 ? arity : 0;
        int open = segment.IndexOf('<', start);
        if (open < 0) return 0;
        int depth = 0, count = 1;
        for (int i = open; i < segment.Length; i++)
        {
            if (segment[i] == '<') depth++;
            else if (segment[i] == '>') depth--;
            else if (segment[i] == ',' && depth == 1) count++;
        }
        return count;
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
