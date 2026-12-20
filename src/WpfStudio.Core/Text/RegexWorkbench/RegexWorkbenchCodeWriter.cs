using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text.RegexWorkbench;

/// <summary>The shapes of C# the workbench writes for a pattern.</summary>
public enum RegexWorkbenchCodeForm
{
    /// <summary>A <c>[GeneratedRegex]</c> partial method: compiled at build time, the fastest choice.</summary>
    GeneratedRegex,
    /// <summary>A <c>static readonly Regex</c> field built with <c>new Regex(…)</c> and a match timeout.</summary>
    Field,
    /// <summary>A one-off <c>Regex.IsMatch(input, …)</c> call with a match timeout.</summary>
    IsMatch,
}

/// <summary>
/// Writes C# for a pattern: the literal in whichever form needs the least escaping (a plain string when nothing needs it, a
/// verbatim string for backslashes, a raw string for quotes or line breaks, escapes only for control characters), the options
/// that apply, and a match timeout for the forms that are not generated at build time.
/// </summary>
public static class RegexWorkbenchCodeWriter
{
    public static IReadOnlyList<(RegexWorkbenchCodeForm Form, string Title)> Forms { get; } =
    [
        (RegexWorkbenchCodeForm.GeneratedRegex, "[GeneratedRegex] partial method"),
        (RegexWorkbenchCodeForm.Field, "new Regex(…) field"),
        (RegexWorkbenchCodeForm.IsMatch, "Regex.IsMatch(…) call"),
    ];

    /// <summary>
    /// The code for <paramref name="form"/>; lines end with \n. <paramref name="newline"/> is the line ending of the file the code
    /// will go into: a line break inside a raw string takes the file's line ending, so a pattern with \n written for a CRLF file
    /// uses a regular string with \n escapes instead, and still matches the same text.
    /// </summary>
    public static string Write(RegexWorkbenchCodeForm form, string pattern, RegexOptions options, TimeSpan timeout, string? name = null, string newline = "\n")
    {
        var literal = newline != "\n" && pattern.Contains('\n', StringComparison.Ordinal) ? Regular(pattern) : Literal(pattern);
        var flags = OptionsText(options);
        var member = Identifier(name);
        return form switch
        {
            RegexWorkbenchCodeForm.GeneratedRegex =>
                $"[GeneratedRegex({literal}{(flags.Length > 0 ? ", " + flags : "")})]\nprivate static partial Regex {member}();",
            RegexWorkbenchCodeForm.Field =>
                $"private static readonly Regex {member} = new({literal}, {(flags.Length > 0 ? flags : "RegexOptions.None")}, {TimeoutText(timeout)});",
            _ => $"Regex.IsMatch(input, {literal}, {(flags.Length > 0 ? flags : "RegexOptions.None")}, {TimeoutText(timeout)})",
        };
    }

    /// <summary><c>RegexOptions.IgnoreCase | RegexOptions.Multiline</c>, in the workbench's order; empty for none.</summary>
    public static string OptionsText(RegexOptions options) =>
        string.Join(" | ", RegexWorkbenchOptionRules.All.Where(option => (options & option.Flag) != 0).Select(option => "RegexOptions." + option.Name));

    /// <summary><c>TimeSpan.FromSeconds(2)</c>, or <c>TimeSpan.FromMilliseconds(500)</c> below a whole second.</summary>
    public static string TimeoutText(TimeSpan timeout) =>
        timeout.TotalSeconds == Math.Floor(timeout.TotalSeconds)
            ? $"TimeSpan.FromSeconds({timeout.TotalSeconds.ToString(CultureInfo.InvariantCulture)})"
            : $"TimeSpan.FromMilliseconds({Math.Round(timeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)})";

    /// <summary>A C# member name from a saved expression's name ("us phone number" becomes UsPhoneNumber); MyPattern when there is none.</summary>
    public static string Identifier(string? name)
    {
        var builder = new StringBuilder();
        var upper = true;
        foreach (var c in name ?? "")
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                builder.Append(upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else upper = true;
        }
        if (builder.Length == 0) return "MyPattern";
        if (char.IsDigit(builder[0])) builder.Insert(0, '_');
        return builder.ToString();
    }

    /// <summary>
    /// The pattern as a C# literal that needs the least escaping. Line breaks go in a multi-line raw string, which survives being
    /// indented; quotes in a raw string; backslashes in a verbatim string. Control characters other than \n, and \r anywhere,
    /// are only exact in a regular string with escapes, so that is used then.
    /// </summary>
    public static string Literal(string pattern)
    {
        if (pattern.Any(c => c != '\n' && char.IsControl(c))) return Regular(pattern);
        if (pattern.Contains('\n', StringComparison.Ordinal)) return MultiLineRaw(pattern);
        if (pattern.Contains('"', StringComparison.Ordinal))
            return pattern.StartsWith('"') || pattern.EndsWith('"') ? MultiLineRaw(pattern) : SingleLineRaw(pattern);
        if (pattern.Contains('\\', StringComparison.Ordinal)) return "@\"" + pattern + "\"";
        return "\"" + pattern + "\"";
    }

    private static string Delimiter(string pattern)
    {
        var longest = 0;
        var run = 0;
        foreach (var c in pattern)
        {
            run = c == '"' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return new string('"', Math.Max(3, longest + 1));
    }

    private static string SingleLineRaw(string pattern)
    {
        var quotes = Delimiter(pattern);
        return quotes + pattern + quotes;
    }

    private static string MultiLineRaw(string pattern)
    {
        var quotes = Delimiter(pattern);
        return quotes + "\n" + pattern + "\n" + quotes;
    }

    private static string Regular(string pattern)
    {
        var builder = new StringBuilder("\"");
        foreach (var c in pattern)
        {
            builder.Append(c switch
            {
                '\\' => "\\\\",
                '"' => "\\\"",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                '\0' => "\\0",
                _ when char.IsControl(c) => "\\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture),
                _ => c.ToString(),
            });
        }
        return builder.Append('"').ToString();
    }

    private const string UsingDirective = "using System.Text.RegularExpressions;";

    /// <summary>
    /// Where to add <c>using System.Text.RegularExpressions;</c> so inserted code compiles: after the last using at the top of
    /// the file (past comments and blank lines), or at its start. Null when the file already has it, global or not.
    /// </summary>
    public static (int Offset, string Text)? UsingInsertion(string text, string newline)
    {
        if (text.Contains(UsingDirective, StringComparison.Ordinal)) return null;
        var lastUsingEnd = -1;
        for (var lineStart = 0; lineStart < text.Length;)
        {
            var lineEnd = text.IndexOf('\n', lineStart);
            var next = lineEnd < 0 ? text.Length : lineEnd + 1;
            var line = text[lineStart..(lineEnd < 0 ? text.Length : lineEnd)].Trim();
            if (line.StartsWith("using ", StringComparison.Ordinal) && line.EndsWith(';') && !line.Contains('(', StringComparison.Ordinal)) lastUsingEnd = next;
            else if (!(line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("/*", StringComparison.Ordinal)
                || line.StartsWith('*') || line.StartsWith('#'))) break;
            lineStart = next;
        }
        if (lastUsingEnd < 0) return (0, UsingDirective + newline + newline);
        return lastUsingEnd == text.Length && !text.EndsWith('\n') ? (lastUsingEnd, newline + UsingDirective) : (lastUsingEnd, UsingDirective + newline);
    }

    /// <summary>
    /// The code to insert at a caret whose line starts with <paramref name="indentation"/>: every line after the first gets the
    /// same indentation, so a multi-line raw string keeps its content (its indentation is measured from its closing quotes).
    /// </summary>
    public static string Indent(string code, string indentation, string newline) =>
        string.Join(newline, code.Split('\n').Select((line, index) => index == 0 ? line : indentation + line));
}
