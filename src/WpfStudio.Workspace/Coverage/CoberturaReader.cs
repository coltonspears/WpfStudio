using System.Globalization;
using System.Xml;

namespace WpfStudio.Workspace.Coverage;

/// <summary>A report as it was written, before its paths are mapped and its names are tidied.</summary>
public sealed record CoberturaReport(IReadOnlyList<string> Sources, IReadOnlyList<CoberturaClass> Classes);

/// <summary>
/// One <c>class</c> element: a type, or a part of one in one file, or a class the compiler made for a lambda, iterator or async method.
/// <paramref name="Package"/> is the assembly.
/// </summary>
public sealed record CoberturaClass(string Package, string Name, string FileName, IReadOnlyList<CoberturaMethod> Methods, IReadOnlyList<CoverageLine> Lines);

public sealed record CoberturaMethod(string Name, string Signature, IReadOnlyList<CoverageLine> Lines);

/// <summary>
/// Reads Cobertura XML as coverlet and the Microsoft collector write it. It streams, so a report of tens of megabytes is read without holding
/// its document, and it passes over elements it does not know.
/// </summary>
public static class CoberturaReader
{
    public static CoberturaReport Read(Stream stream, CancellationToken cancellationToken = default)
    {
        // No DTD: a report has none, and one could make the reader fetch or expand things.
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true, IgnoreWhitespace = true, XmlResolver = null });
        var sources = new List<string>();
        var classes = new List<CoberturaClass>();
        string package = "";
        int read = 0;
        // Reading a source's text moves on to the node after it, which must not be skipped.
        bool isAtNext = false;
        while (isAtNext || reader.Read())
        {
            isAtNext = false;
            if (reader.NodeType != XmlNodeType.Element) continue;
            if ((++read & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            switch (reader.LocalName)
            {
                case "source" when !reader.IsEmptyElement:
                    var source = reader.ReadElementContentAsString().Trim();
                    if (source.Length > 0) sources.Add(source);
                    isAtNext = true;
                    break;
                case "package":
                    package = reader.GetAttribute("name") ?? "";
                    break;
                case "class":
                    classes.Add(ReadClass(reader, package));
                    break;
            }
        }
        return new(sources, classes);
    }

    public static CoberturaReport Read(string path, CancellationToken cancellationToken = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
        return Read(stream, cancellationToken);
    }

    private static CoberturaClass ReadClass(XmlReader reader, string package)
    {
        var name = reader.GetAttribute("name") ?? "";
        var fileName = reader.GetAttribute("filename") ?? "";
        var methods = new List<CoberturaMethod>();
        var lines = new List<CoverageLine>();
        if (reader.IsEmptyElement) return new(package, name, fileName, methods, lines);
        int depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (reader.LocalName == "method") methods.Add(ReadMethod(reader));
            // The class's own lines, which are those of its methods again plus any outside them.
            else if (reader.LocalName == "line" && Line(reader) is { } line) lines.Add(line);
        }
        return new(package, name, fileName, methods, lines);
    }

    private static CoberturaMethod ReadMethod(XmlReader reader)
    {
        var name = reader.GetAttribute("name") ?? "";
        var signature = reader.GetAttribute("signature") ?? "";
        var lines = new List<CoverageLine>();
        if (reader.IsEmptyElement) return new(name, signature, lines);
        int depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "line" && Line(reader) is { } line) lines.Add(line);
        return new(name, signature, lines);
    }

    /// <summary>A <c>line</c> element; its <c>conditions</c> children, if any, say nothing that its condition-coverage does not.</summary>
    private static CoverageLine? Line(XmlReader reader)
    {
        if (!int.TryParse(reader.GetAttribute("number"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number <= 0) return null;
        // Hits can pass what an int holds in a long loop; the count only has to say that it ran.
        var hits = long.TryParse(reader.GetAttribute("hits"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ? (int)Math.Clamp(count, 0, int.MaxValue) : 0;
        int covered = 0, branches = 0;
        if (string.Equals(reader.GetAttribute("branch"), "true", StringComparison.OrdinalIgnoreCase)) ParseConditions(reader.GetAttribute("condition-coverage"), out covered, out branches);
        return new(number, hits, covered, branches);
    }

    /// <summary>"50% (1/2)".</summary>
    internal static void ParseConditions(string? text, out int covered, out int branches)
    {
        covered = branches = 0;
        if (text is null) return;
        int open = text.IndexOf('('), slash = text.IndexOf('/', Math.Max(open, 0)), close = text.IndexOf(')', Math.Max(slash, 0));
        if (open < 0 || slash < 0 || close < 0) return;
        if (int.TryParse(text.AsSpan(open + 1, slash - open - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c)
            && int.TryParse(text.AsSpan(slash + 1, close - slash - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) && b > 0)
        {
            branches = b;
            covered = Math.Clamp(c, 0, b);
        }
    }
}
