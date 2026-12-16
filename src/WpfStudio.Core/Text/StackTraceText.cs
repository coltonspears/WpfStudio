using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text;

/// <summary>
/// One call in a stack trace. <paramref name="Type"/> and <paramref name="Method"/> are as the source names them, also where the
/// compiler moved the body into a lambda, an iterator or an async state machine. The file is known only when symbols were.
/// </summary>
public sealed record StackFrameText(string Type, string Method, string? Path, int Line, string Text);

/// <summary>Reads the stack traces .NET writes, wherever they were copied from: a log, an exception dialog, a bug report.</summary>
public static partial class StackTraceText
{
    private const int MaximumFrames = 500;

    /// <summary>The frames in <paramref name="text"/>, in order. Lines that are no frame are passed over.</summary>
    public static IReadOnlyList<StackFrameText> Parse(string text)
    {
        var frames = new List<StackFrameText>();
        foreach (Match match in Frame().Matches(text))
        {
            var (type, method) = Names(match.Groups["name"].Value);
            var path = match.Groups["path"] is { Success: true } file ? file.Value.Trim() : null;
            frames.Add(new(type, method, path, path is not null && int.TryParse(match.Groups["line"].Value, out int line) ? line : 0, match.Value.Trim()));
            if (frames.Count == MaximumFrames) break;
        }
        return frames;
    }

    /// <summary>The exception the trace begins with, such as <c>System.InvalidOperationException: No such row</c>, or null.</summary>
    public static string? Headline(string text) => Exception().Match(text) is { Success: true } match ? match.Value.Trim() : null;

    private static (string Type, string Method) Names(string name)
    {
        // The generic arguments of a method follow it in square brackets.
        if (name.EndsWith(']') && name.LastIndexOf('[') is > 0 and var generic) name = name[..generic];
        // Shop.Cart.<LoadAsync>d__7.MoveNext is the body of LoadAsync; Shop.Cart.<>c.<Sum>b__2_0 a lambda in Sum; Shop.Cart.<Sum>g__Add|2_0 a local function in it.
        var compiled = Compiled().Match(name);
        if (compiled.Success) return (Plain(compiled.Groups["type"].Value), compiled.Groups["method"].Value);
        int dot = name.EndsWith("..ctor", StringComparison.Ordinal) || name.EndsWith("..cctor", StringComparison.Ordinal) ? name.LastIndexOf("..", StringComparison.Ordinal) : name.LastIndexOf('.');
        if (dot < 0) return ("", name);
        var type = Plain(name[..dot]);
        var method = name[(dot + 1)..];
        // A constructor is declared under its type's name, and a property's accessors under the property's.
        if (method is ".ctor" or ".cctor") method = type[(type.LastIndexOf('.') + 1)..];
        else if (method.StartsWith("get_", StringComparison.Ordinal) || method.StartsWith("set_", StringComparison.Ordinal) || method.StartsWith("add_", StringComparison.Ordinal)) method = method[4..];
        else if (method.StartsWith("remove_", StringComparison.Ordinal)) method = method[7..];
        return (type, method);
    }

    /// <summary>A type as C# names it: without the number of generic parameters, and with nested types after a dot.</summary>
    private static string Plain(string type) => Arity().Replace(type.Replace('+', '.').TrimEnd('.'), "");

    // "at" is translated by the runtime's language ("bei", "à", "в") and "in … :line" with it, so neither is matched by its word.
    [GeneratedRegex(@"^[ \t]*(?:\p{L}{1,4}[ \t]+)(?<name>[^\s(]*\.[^\s(]+)[ \t]*\([^()\r\n]*(?:\([^()\r\n]*\)[^()\r\n]*)*\)(?:[ \t]+\p{L}{1,4}[ \t]+(?<path>(?:[A-Za-z]:[\\/]|/|\\\\)[^\r\n]*?):\p{L}+[ \t]+(?<line>\d+))?", RegexOptions.Multiline)]
    private static partial Regex Frame();

    [GeneratedRegex(@"^(?<type>[^<]*?)(?:[.+]<>c(?:__DisplayClass[\w]*)?)?[.+]<+(?<method>[\w.]+)>(?:d__|b__|g__|d\b)", RegexOptions.None)]
    private static partial Regex Compiled();

    [GeneratedRegex(@"`\d+(?:\[[^\]]*\])?")]
    private static partial Regex Arity();

    [GeneratedRegex(@"(?:[A-Za-z_]\w*\.)*[A-Za-z_]\w*(?:Exception|Error)\b(?::[^\r\n]*)?")]
    private static partial Regex Exception();
}
