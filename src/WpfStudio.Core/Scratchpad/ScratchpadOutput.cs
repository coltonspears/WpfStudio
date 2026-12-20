using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Scratchpad;

/// <summary>
/// A compiler or build message from a scratchpad run. <see cref="Line"/> and <see cref="Column"/> are 1-based, and 0 for a
/// message about the whole project (a restore error, for instance).
/// </summary>
public sealed record ScratchpadDiagnostic(string Path, int Line, int Column, string Severity, string Code, string Message)
{
    public bool IsError => Severity == "error";
    public bool HasLocation => Line > 0;

    public override string ToString() => HasLocation
        ? $"{System.IO.Path.GetFileName(Path)}({Line},{Column}): {Severity} {Code}: {Message}"
        : $"{System.IO.Path.GetFileName(Path)}: {Severity} {Code}: {Message}";
}

/// <summary>One frame of a run-time exception's stack trace that names a source line.</summary>
public sealed record ScratchpadStackFrame(string Method, string Path, int Line);

/// <summary>The parts of a scratchpad run, as far as the output tells them apart.</summary>
public enum ScratchpadPhase { Building, Running, Finished }

/// <summary>
/// Reads the output of <c>dotnet run file.cs -v:m</c>: compiler and build diagnostics, the line that ends the build
/// (<c>  Scratch 1.cs -> …/Scratch 1.dll</c>) and stack frames of an unhandled exception.
/// </summary>
public static partial class ScratchpadOutput
{
    // path(line,col): error CS1002: message [project]   (also path(line,col,endLine,endCol) and paths with spaces or parentheses)
    [GeneratedRegex(@"^\s*(?<path>.+?)\((?<line>\d+),(?<column>\d+)(?:,\d+,\d+)?\)\s*:\s*(?<severity>error|warning|info)\s+(?<code>[A-Za-z]+\d+)\s*:\s*(?<message>.*?)(?:\s+\[(?<project>[^\[\]]+)\])?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex LocatedDiagnostic();

    // path : error NU1101: message [project]   (a message about a whole file or project)
    [GeneratedRegex(@"^\s*(?<path>[^:]+?|[A-Za-z]:[\\/][^:]+?)\s*:\s*(?<severity>error|warning)\s+(?<code>[A-Za-z]+\d+)\s*:\s*(?<message>.*?)(?:\s+\[(?<project>[^\[\]]+)\])?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex FileDiagnostic();

    //    at Program.<Main>$(String[] args) in C:\Users\me\Scratch 1.cs:line 12
    [GeneratedRegex(@"^\s*at (?<method>.+?) in (?<path>.+):line (?<line>\d+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Frame();

    /// <summary>The diagnostic a line of build output reports, or null.</summary>
    public static ScratchpadDiagnostic? ParseDiagnostic(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var match = LocatedDiagnostic().Match(line);
        if (match.Success)
            return new(match.Groups["path"].Value.Trim(), Number(match.Groups["line"].Value), Number(match.Groups["column"].Value),
                match.Groups["severity"].Value, match.Groups["code"].Value, match.Groups["message"].Value.Trim());
        match = FileDiagnostic().Match(line);
        return match.Success
            ? new(match.Groups["path"].Value.Trim(), 0, 0, match.Groups["severity"].Value, match.Groups["code"].Value, match.Groups["message"].Value.Trim())
            : null;
    }

    /// <summary>The stack frame a line of an exception's trace names, or null.</summary>
    public static ScratchpadStackFrame? ParseFrame(string line)
    {
        var match = Frame().Match(line);
        return match.Success ? new(match.Groups["method"].Value.Trim(), match.Groups["path"].Value.Trim(), Number(match.Groups["line"].Value)) : null;
    }

    /// <summary>Every distinct diagnostic of the output, in order. The SDK can print the same message twice (as it happens, then in a summary).</summary>
    public static IReadOnlyList<ScratchpadDiagnostic> Diagnostics(IEnumerable<string> lines) =>
        lines.Select(ParseDiagnostic).OfType<ScratchpadDiagnostic>().Distinct().ToArray();

    /// <summary>The stack frames of the output that point into <paramref name="file"/>, in order.</summary>
    public static IReadOnlyList<ScratchpadStackFrame> FramesIn(IEnumerable<string> lines, string file) =>
        lines.Select(ParseFrame).OfType<ScratchpadStackFrame>().Where(frame => SamePath(frame.Path, file)).ToArray();

    /// <summary>True for the line with which the build of <paramref name="file"/> ends: <c>  name.cs -> …</c>.</summary>
    public static bool IsBuildEnd(string line, string file) =>
        line.StartsWith("  ", StringComparison.Ordinal) && line.TrimStart().StartsWith(System.IO.Path.GetFileName(file) + " -> ", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True for a line the SDK writes while it restores and builds, as opposed to the program's own output: restore progress,
    /// a referenced project's output line, a diagnostic and the build-failed sentence.
    /// </summary>
    public static bool IsBuildLine(string line)
    {
        if (line.Length == 0) return true;
        if (ParseDiagnostic(line) is not null) return true;
        if (line.StartsWith("The build failed.", StringComparison.Ordinal)) return true;
        if (!line.StartsWith("  ", StringComparison.Ordinal)) return false;
        var text = line.TrimStart();
        return text.StartsWith("Determining projects to restore", StringComparison.Ordinal)
            || text.StartsWith("Restored ", StringComparison.Ordinal)
            || text.StartsWith("Restoring ", StringComparison.Ordinal)
            || text.StartsWith("Failed to restore ", StringComparison.Ordinal)
            || text.StartsWith("All projects are up-to-date for restore", StringComparison.Ordinal)
            || text.Contains(" projects are up-to-date for restore", StringComparison.Ordinal)
            || text.Contains(" -> ", StringComparison.Ordinal);
    }

    public static bool SamePath(string left, string right)
    {
        try
        {
            return string.Equals(System.IO.Path.GetFullPath(left), System.IO.Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>"3 errors; first at line 12", "1 warning", or "" when there are none.</summary>
    public static string Summary(IReadOnlyList<ScratchpadDiagnostic> diagnostics, string file)
    {
        var errors = diagnostics.Where(diagnostic => diagnostic.IsError).ToArray();
        var warnings = diagnostics.Count(diagnostic => diagnostic.Severity == "warning");
        if (errors.Length > 0)
        {
            var first = errors.FirstOrDefault(error => error.HasLocation && SamePath(error.Path, file));
            return Count(errors.Length, "error") + (first is null ? "" : "; first at line " + first.Line.ToString(CultureInfo.InvariantCulture));
        }
        return warnings > 0 ? Count(warnings, "warning") : "";
    }

    /// <summary>"1.2 s" or "350 ms".</summary>
    public static string Seconds(TimeSpan elapsed) => elapsed.TotalSeconds >= 1
        ? elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s"
        : Math.Max(0, (int)elapsed.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " ms";

    private static string Count(int count, string noun) => count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? "" : "s");
    private static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
