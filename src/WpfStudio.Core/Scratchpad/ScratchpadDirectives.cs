namespace WpfStudio.Core.Scratchpad;

/// <summary>The kinds of <c>#:</c> directive a file-based program understands.</summary>
public enum ScratchpadDirectiveKind { Package, Project, Property, Sdk, Other }

/// <summary>
/// One <c>#:</c> line of a scratchpad's header. <see cref="Name"/> is the package id, the property name or the project path;
/// <see cref="Value"/> the package version (empty when none) or the property value. <see cref="Line"/> counts from 0.
/// </summary>
public sealed record ScratchpadDirective(ScratchpadDirectiveKind Kind, string Name, string Value, int Line, string Text);

/// <summary>
/// Reads and edits the directives at the top of a file-based program: an optional <c>#!</c> first line, then <c>#:package</c>,
/// <c>#:project</c>, <c>#:property</c> and <c>#:sdk</c> lines among blank lines and <c>//</c> comments. Only that header is ever
/// changed. New directives go directly under the last existing one, or at the top (under a <c>#!</c> line) with a blank line
/// between them and the code. The file's line ending and a leading byte order mark are kept.
/// </summary>
public static class ScratchpadDirectives
{
    /// <summary>The directives of the header, in file order.</summary>
    public static IReadOnlyList<ScratchpadDirective> Read(string text)
    {
        var lines = Split(text, out _, out _);
        return Header(lines).Select(index => Parse(lines[index], index)).OfType<ScratchpadDirective>().ToArray();
    }

    /// <summary>Adds <c>#:package id@version</c>, or replaces the version of a line for the same package (ids compare without case).</summary>
    public static string SetPackage(string text, string id, string? version)
    {
        var line = "#:package " + id.Trim() + (string.IsNullOrWhiteSpace(version) ? "" : "@" + version.Trim());
        return Replace(text, directive => directive.Kind == ScratchpadDirectiveKind.Package && directive.Name.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase), line);
    }

    /// <summary>Removes every <c>#:package</c> line for <paramref name="id"/>.</summary>
    public static string RemovePackage(string text, string id) =>
        Remove(text, directive => directive.Kind == ScratchpadDirectiveKind.Package && directive.Name.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the header references the project at <paramref name="projectPath"/> (compared as written).</summary>
    public static bool HasProject(string text, string projectPath) => Read(text).Any(directive => IsProject(directive, projectPath));

    /// <summary>Adds <c>#:project path</c> unless the same path is already referenced.</summary>
    public static string AddProject(string text, string projectPath) =>
        HasProject(text, projectPath) ? text : Replace(text, _ => false, "#:project " + projectPath.Trim());

    /// <summary>Removes the <c>#:project</c> lines for <paramref name="projectPath"/>.</summary>
    public static string RemoveProject(string text, string projectPath) => Remove(text, directive => IsProject(directive, projectPath));

    /// <summary>Adds <c>#:property name=value</c>, or replaces the value of the line for the same property (names compare without case).</summary>
    public static string SetProperty(string text, string name, string value) =>
        Replace(text, directive => directive.Kind == ScratchpadDirectiveKind.Property && directive.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase),
            "#:property " + name.Trim() + "=" + value.Trim());

    /// <summary>Removes the <c>#:property</c> lines for <paramref name="name"/>.</summary>
    public static string RemoveProperty(string text, string name) =>
        Remove(text, directive => directive.Kind == ScratchpadDirectiveKind.Property && directive.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The value of the <c>#:property</c> for <paramref name="name"/>, or null.</summary>
    public static string? Property(string text, string name) =>
        Read(text).LastOrDefault(directive => directive.Kind == ScratchpadDirectiveKind.Property && directive.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    private static bool IsProject(ScratchpadDirective directive, string projectPath) =>
        directive.Kind == ScratchpadDirectiveKind.Project && Normalize(directive.Name).Equals(Normalize(projectPath), StringComparison.OrdinalIgnoreCase);

    // The same project written with the other separator, or with a trailing space, is still the same reference.
    private static string Normalize(string path) => path.Trim().Replace('\\', '/');

    /// <summary>Replaces the first directive <paramref name="match"/> accepts with <paramref name="line"/> (removing later matches), or inserts it.</summary>
    private static string Replace(string text, Func<ScratchpadDirective, bool> match, string line)
    {
        var lines = Split(text, out var newline, out var bom);
        var header = Header(lines);
        var matches = header.Select(index => Parse(lines[index], index)).OfType<ScratchpadDirective>().Where(match).Select(directive => directive.Line).ToArray();
        if (matches.Length > 0)
        {
            lines[matches[0]] = line + Ending(lines[matches[0]]);
            foreach (var index in matches.Skip(1).Reverse()) lines.RemoveAt(index);
            return Join(lines, bom);
        }
        var directives = header.Where(index => lines[index].TrimStart().StartsWith("#:", StringComparison.Ordinal)).ToArray();
        if (directives.Length > 0)
        {
            Insert(lines, directives[^1] + 1, line, newline);
            return Join(lines, bom);
        }
        var at = lines.Count > 0 && lines[0].StartsWith("#!", StringComparison.Ordinal) ? 1 : 0;
        Insert(lines, at, line, newline);
        // Keep a blank line between the directives and the code that follows, unless that is already spaced or there is none.
        if (at + 1 < lines.Count && Content(lines[at + 1]).Trim().Length > 0) Insert(lines, at + 1, "", newline);
        return Join(lines, bom);
    }

    private static string Remove(string text, Func<ScratchpadDirective, bool> match)
    {
        var lines = Split(text, out _, out var bom);
        var header = Header(lines);
        var directives = header.Select(index => Parse(lines[index], index)).OfType<ScratchpadDirective>().ToArray();
        var removed = directives.Where(match).Select(directive => directive.Line).ToArray();
        if (removed.Length == 0) return text;
        foreach (var index in removed.Reverse()) lines.RemoveAt(index);
        // With the last directive gone, the blank line that separated the directives from the code has nothing left to separate.
        var first = lines.Count > 0 && lines[0].StartsWith("#!", StringComparison.Ordinal) ? 1 : 0;
        if (directives.Length == removed.Length && removed[0] == first && first < lines.Count - 1 && Content(lines[first]).Trim().Length == 0) lines.RemoveAt(first);
        return Join(lines, bom);
    }

    /// <summary>Inserts a line with the file's line ending, ending the line before it first when that was the last line without one.</summary>
    private static void Insert(List<string> lines, int index, string line, string newline)
    {
        if (index == lines.Count && index > 0 && Ending(lines[index - 1]).Length == 0) lines[index - 1] += newline;
        lines.Insert(index, index == lines.Count && lines.Count > 0 && lines[^1].Length == 0 ? line : line + newline);
    }

    /// <summary>The indexes of the header's lines: a <c>#!</c> first line, then directives, blank lines and line comments up to the first code.</summary>
    private static List<int> Header(List<string> lines)
    {
        var header = new List<int>();
        for (var index = 0; index < lines.Count; index++)
        {
            var line = Content(lines[index]).Trim();
            if (index == 0 && lines[0].StartsWith("#!", StringComparison.Ordinal))
            {
                header.Add(index);
                continue;
            }
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("#:", StringComparison.Ordinal))
            {
                header.Add(index);
                continue;
            }
            break;
        }
        return header;
    }

    private static ScratchpadDirective? Parse(string raw, int index)
    {
        var line = Content(raw).Trim();
        if (!line.StartsWith("#:", StringComparison.Ordinal)) return null;
        var space = line.IndexOfAny([' ', '\t']);
        var keyword = (space < 0 ? line[2..] : line[2..space]).ToLowerInvariant();
        var rest = space < 0 ? "" : line[(space + 1)..].Trim();
        switch (keyword)
        {
            case "package":
            case "sdk":
                {
                    var at = rest.IndexOf('@', StringComparison.Ordinal);
                    var kind = keyword == "package" ? ScratchpadDirectiveKind.Package : ScratchpadDirectiveKind.Sdk;
                    return at < 0 ? new(kind, rest, "", index, line) : new(kind, rest[..at].Trim(), rest[(at + 1)..].Trim(), index, line);
                }
            case "project":
                return new(ScratchpadDirectiveKind.Project, rest, "", index, line);
            case "property":
                {
                    var equals = rest.IndexOf('=', StringComparison.Ordinal);
                    return equals < 0 ? new(ScratchpadDirectiveKind.Property, rest, "", index, line) : new(ScratchpadDirectiveKind.Property, rest[..equals].Trim(), rest[(equals + 1)..].Trim(), index, line);
                }
            default:
                return new(ScratchpadDirectiveKind.Other, keyword, rest, index, line);
        }
    }

    /// <summary>The lines with their own endings, so lines that are not edited come back exactly as they were.</summary>
    private static List<string> Split(string text, out string newline, out bool bom)
    {
        bom = text.StartsWith('\uFEFF');
        if (bom) text = text[1..];
        var lf = text.IndexOf('\n', StringComparison.Ordinal);
        newline = lf > 0 && text[lf - 1] == '\r' ? "\r\n" : lf >= 0 ? "\n" : Environment.NewLine;
        var lines = new List<string>();
        var start = 0;
        for (var index = text.IndexOf('\n', StringComparison.Ordinal); index >= 0; index = text.IndexOf('\n', start))
        {
            lines.Add(text[start..(index + 1)]);
            start = index + 1;
        }
        lines.Add(text[start..]);
        return lines;
    }

    private static string Content(string line) => line.TrimEnd('\n').TrimEnd('\r');
    private static string Ending(string line) => line[Content(line).Length..];
    private static string Join(List<string> lines, bool bom) => (bom ? "\uFEFF" : "") + string.Concat(lines);
}
