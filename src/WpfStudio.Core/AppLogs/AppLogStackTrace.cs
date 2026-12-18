using System.Text.RegularExpressions;

namespace WpfStudio.Core.AppLogs;

/// <summary>A line of an exception's text: a stack frame with its method, and its file and line when the build had symbols, or plain text.</summary>
/// <param name="Line">1-based, with <paramref name="File"/>.</param>
public sealed record AppLogStackLine(string Text, string? Method, string? File, int? Line)
{
    public bool IsFrame => Method is not null;
    public bool HasSource => File is not null && Line is not null;
}

/// <summary>.NET stack traces as exceptions write them: <c>at Ns.Type.Method(args) in C:\path\File.cs:line 42</c>.</summary>
public static partial class AppLogStackTrace
{
    /// <summary>The most lines an exception is split into; a longer one ends with a line that says how many were left.</summary>
    public const int MaxLines = 2000;

    /// <summary>Every line of the exception's text, frames read into their method, file and line; the message lines and the "End of inner exception" markers stay text.</summary>
    public static IReadOnlyList<AppLogStackLine> Parse(string? exception)
    {
        if (string.IsNullOrEmpty(exception)) return [];
        var lines = exception.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        var result = new List<AppLogStackLine>(Math.Min(lines.Length, MaxLines + 1));
        foreach (string line in lines.Take(MaxLines)) result.Add(ParseLine(line));
        if (lines.Length > MaxLines) result.Add(new($"… {lines.Length - MaxLines:N0} more lines", null, null, null));
        return result;
    }

    /// <summary>One line: a frame when it is one, text otherwise.</summary>
    public static AppLogStackLine ParseLine(string line)
    {
        var match = Frame().Match(line);
        if (!match.Success) return new(line, null, null, null);
        string method = match.Groups["method"].Value.Trim();
        if (!match.Groups["file"].Success) return new(line, method, null, null);
        return int.TryParse(match.Groups["line"].ValueSpan, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number) && number > 0
            ? new(line, method, match.Groups["file"].Value.Trim(), number)
            : new(line, method, null, null);
    }

    [GeneratedRegex(@"^\s*at (?<method>[^\s(]+\(.*?\))(?: in (?<file>.+?):line (?<line>\d+))?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Frame();
}
