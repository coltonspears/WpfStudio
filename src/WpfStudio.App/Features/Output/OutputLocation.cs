using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.App.Features.Output;

/// <summary>A place in a file that a line of output names; <paramref name="Start"/> and <paramref name="Length"/> are where in the line it does.</summary>
public sealed partial record OutputLocation(string Path, int Line, int Column, int Start, int Length)
{
    /// <summary>The first place a compiler message or a frame of a stack trace names, or null.</summary>
    public static OutputLocation? Find(string line)
    {
        // Most lines name no place, and a line of a log can be very long.
        if (line.Length > 4000 || !line.Contains(":\\", StringComparison.Ordinal)) return null;
        var match = CompilerMessage().Match(line);
        if (!match.Success) match = StackFrame().Match(line);
        if (!match.Success || !int.TryParse(match.Groups["line"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var row)) return null;
        var column = int.TryParse(match.Groups["column"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 1;
        var file = match.Groups["file"];
        return new(file.Value, Math.Max(1, row), Math.Max(1, column), file.Index, match.Groups["place"].Index + match.Groups["place"].Length - file.Index);
    }

    [GeneratedRegex(@"(?<![\w:\\])(?<place>(?<file>[A-Za-z]:\\[^<>|""?*:()\r\n]+(?:\([^<>|""?*:()\r\n]*[^\d,<>|""?*:()\r\n][^<>|""?*:()\r\n]*\)[^<>|""?*:()\r\n]*)*)\((?<line>\d+)(?:,(?<column>\d+))?(?:,\d+)*\))\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex CompilerMessage();

    [GeneratedRegex(@"\b(?<place>(?<file>[A-Za-z]:\\[^<>|""?*:\r\n]+):line (?<line>\d+))", RegexOptions.CultureInvariant)]
    private static partial Regex StackFrame();
}
