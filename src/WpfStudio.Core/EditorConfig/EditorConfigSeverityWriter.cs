using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.EditorConfig;

/// <summary>
/// Sets <c>dotnet_diagnostic.&lt;id&gt;.severity</c> in an <c>.editorconfig</c>, the way the compiler and analyzers read a rule's
/// severity. An existing line for the rule is changed in place rather than repeated; otherwise the line goes at the end of the
/// file's <c>[*.cs]</c> section, which is added when there is none. Every other byte stays as it was, line endings included.
/// </summary>
public static partial class EditorConfigSeverityWriter
{
    /// <summary>The values a rule's severity can take, mildest first. Anything else is refused.</summary>
    public static IReadOnlyList<string> Severities { get; } = ["none", "silent", "suggestion", "warning", "error"];

    /// <summary>The section a new rule line goes in.</summary>
    public const string Section = "*.cs";

    public static string Key(string diagnosticId) => "dotnet_diagnostic." + diagnosticId + ".severity";

    /// <summary>
    /// The <c>.editorconfig</c> to write for a file: the nearest one in its folder or a folder above, up to the solution's folder when the
    /// file is inside it, so a file in the user's home folder is never changed for a solution; with none, a new one in the solution's folder.
    /// A file outside the solution's folder (a linked file, a project elsewhere) is not covered by the solution's file, so with none above it
    /// the new one goes in <paramref name="projectDirectory"/> when that holds the file, and beside the file otherwise.
    /// </summary>
    public static (string Path, bool Exists) Target(string filePath, string solutionDirectory, string? projectDirectory = null)
    {
        var file = Path.GetFullPath(filePath);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(solutionDirectory));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var inside = file.StartsWith(root + Path.DirectorySeparatorChar, comparison);
        for (var directory = Path.GetDirectoryName(file); !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
        {
            var candidate = Path.Combine(directory, EditorConfigResolver.FileName);
            if (File.Exists(candidate)) return (candidate, true);
            if (inside && string.Equals(Path.TrimEndingDirectorySeparator(directory), root, comparison)) break;
        }
        if (inside) return (Path.Combine(root, EditorConfigResolver.FileName), false);
        var project = projectDirectory is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory));
        var folder = project is not null && file.StartsWith(project + Path.DirectorySeparatorChar, comparison) ? project : Path.GetDirectoryName(file)!;
        return (Path.Combine(folder, EditorConfigResolver.FileName), false);
    }

    /// <summary>
    /// True for a problem whose rule an <c>.editorconfig</c> severity, a <c>#pragma warning</c> or a <c>SuppressMessage</c> can reach: one with a
    /// rule id, in a C# file. Problems in XAML, and those MSBuild reports about the project, are not.
    /// </summary>
    public static bool IsCSharpRule(string? path, string? diagnosticId) => path is not null && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && IsValidId(diagnosticId);

    /// <summary>True for an id that can be written into a key: letters, digits and underscores, as every analyzer id is.</summary>
    public static bool IsValidId([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? diagnosticId) => !string.IsNullOrEmpty(diagnosticId) && diagnosticId.Length <= 64 && IdPattern().IsMatch(diagnosticId);

    /// <summary>
    /// The text of the <c>.editorconfig</c> with the rule set. <paramref name="text"/> is null for a file that does not exist yet, which is
    /// written with <c>root = true</c> when <paramref name="root"/> says so. <paramref name="relativePath"/> is the file the rule was chosen
    /// for, relative to the <c>.editorconfig</c>'s folder with forward slashes: a line for the rule is updated in any section that applies to
    /// it. <paramref name="newLine"/> is used only when the text has no line break of its own to copy.
    /// </summary>
    public static string Apply(string? text, string diagnosticId, string severity, string relativePath = "File.cs", bool root = true, string newLine = "\r\n")
    {
        if (!IsValidId(diagnosticId)) throw new ArgumentException("A rule id is letters, digits and underscores.", nameof(diagnosticId));
        if (!Severities.Contains(severity, StringComparer.Ordinal)) throw new ArgumentException("The severity must be one of " + string.Join(", ", Severities) + ".", nameof(severity));
        var key = Key(diagnosticId);
        var line = key + " = " + severity;
        if (text is null) return (root ? "root = true" + newLine + newLine : "") + "[" + Section + "]" + newLine + line + newLine;

        var lineBreak = text.IndexOf('\n', StringComparison.Ordinal) is var first and >= 0 ? first > 0 && text[first - 1] == '\r' ? "\r\n" : "\n" : newLine;
        var ignoreCase = OperatingSystem.IsWindows();
        var lines = Lines(text);
        int update = -1, appendAfter = -1;
        var inSection = false;
        var applies = false;
        var isCs = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var content = text.AsSpan(lines[i].Start, lines[i].Length).Trim();
            if (content.IsEmpty || content[0] is '#' or ';')
            {
                continue;
            }
            if (content[0] == '[')
            {
                var end = content.LastIndexOf(']');
                if (end <= 1) continue;
                var name = content[1..end].ToString();
                inSection = true;
                applies = name.Length <= 4096 && EditorConfigGlob.Parse(name, ignoreCase).IsMatch(relativePath);
                isCs = name.Trim() == Section;
                if (isCs) appendAfter = i;
                continue;
            }
            if (isCs) appendAfter = i;
            var equals = content.IndexOf('=');
            if (!inSection || !applies || equals <= 0) continue;
            if (content[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) update = i;
        }

        if (update >= 0)
        {
            // Only the value changes: the key's spelling and the spacing around '=' are the author's.
            var (start, length) = lines[update];
            var equals = text.IndexOf('=', start, length);
            var valueStart = equals + 1;
            while (valueStart < start + length && text[valueStart] is ' ' or '\t') valueStart++;
            var valueEnd = start + length;
            while (valueEnd > valueStart && char.IsWhiteSpace(text[valueEnd - 1])) valueEnd--;
            return string.Concat(text.AsSpan(0, valueStart), severity, text.AsSpan(valueEnd));
        }
        if (appendAfter >= 0)
        {
            var (start, length) = lines[appendAfter];
            var end = start + length;
            // A line that ends the file without a line break keeps the file ending that way.
            if (end >= text.Length || text[end] is not ('\r' or '\n')) return string.Concat(text.AsSpan(0, end), lineBreak + line, text.AsSpan(end));
            var next = text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? end + 2 : end + 1;
            return string.Concat(text.AsSpan(0, next), line + lineBreak, text.AsSpan(next));
        }
        var builder = new StringBuilder(text);
        if (text.Length > 0 && !text.EndsWith('\n')) builder.Append(lineBreak);
        if (text.Trim().Length > 0 && !(text.EndsWith(lineBreak + lineBreak, StringComparison.Ordinal))) builder.Append(lineBreak);
        return builder.Append('[').Append(Section).Append(']').Append(lineBreak).Append(line).Append(lineBreak).ToString();
    }

    /// <summary>
    /// <see cref="Apply(string?, string, string, string, bool, string)"/> on a file's bytes: they are read and written back in the
    /// encoding they came in, with or without a byte order mark as before. Null bytes make a new UTF-8 file without a mark.
    /// </summary>
    public static byte[] Apply(byte[]? bytes, string diagnosticId, string severity, string relativePath = "File.cs", bool root = true, string newLine = "\r\n")
    {
        if (bytes is null) return new UTF8Encoding(false).GetBytes(Apply((string?)null, diagnosticId, severity, relativePath, root, newLine));
        var (text, encoding) = TextEncoding.Decode(bytes);
        return TextEncoding.Encode(Apply(text, diagnosticId, severity, relativePath, root, newLine), encoding).Bytes;
    }

    /// <summary>Each line's start and length without its line break.</summary>
    private static List<(int Start, int Length)> Lines(string text)
    {
        var lines = new List<(int, int)>();
        var start = 0;
        while (start <= text.Length)
        {
            var next = text.IndexOf('\n', start);
            if (next < 0)
            {
                if (start < text.Length) lines.Add((start, text.Length - start));
                break;
            }
            var end = next > start && text[next - 1] == '\r' ? next - 1 : next;
            lines.Add((start, end - start));
            start = next + 1;
        }
        return lines;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_]+\z")]
    private static partial Regex IdPattern();
}
