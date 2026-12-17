using WpfStudio.Contracts;
using WpfStudio.Core.Formatting;

namespace WpfStudio.Core.Text;

/// <summary>
/// Reads a file for the parts a save must leave alone: C# through the reader the caller passes (the Roslyn parser),
/// XML and XAML through <see cref="XmlProtectedText"/>; plain text, Markdown and JSON have none, since their strings
/// cannot run past a line end. Any other file type, and a file that does not parse, is unknown, and a save then trims
/// nothing in it.
/// </summary>
public static class SaveTextProtection
{
    private static readonly HashSet<string> Plain = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".markdown", ".json" };

    private static readonly HashSet<string> Xml = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xaml", ".axaml", ".xml", ".csproj", ".vbproj", ".fsproj", ".proj", ".props", ".targets", ".resx", ".config", ".nuspec",
        ".manifest", ".xsd", ".xslt", ".xsl", ".slnx", ".ruleset", ".runsettings", ".pubxml", ".vsixmanifest", ".appxmanifest",
    };

    /// <param name="readCSharp">The C# reader: the verbatim and line-break ranges, or null when the text has syntax errors.</param>
    public static TextProtection Read(string path, string text, Func<string, CancellationToken, (IReadOnlyList<SourceRange> Verbatim, IReadOnlyList<SourceRange> LineBreaks)?> readCSharp,
        CancellationToken token = default)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".cs", StringComparison.OrdinalIgnoreCase) || extension.Equals(".csx", StringComparison.OrdinalIgnoreCase))
            return readCSharp(text, token) is { } csharp ? TextProtection.Read(new(Spans(csharp.Verbatim), Spans(csharp.LineBreaks)))
                : TextProtection.Unreadable("it has syntax errors, so its string literals cannot be told apart", endIsSafe: false);
        if (Xml.Contains(extension))
            return XmlProtectedText.Read(text, token) is { } xml ? TextProtection.Read(xml)
                : TextProtection.Unreadable("its markup is incomplete, so its values and preserved text cannot be told apart", endIsSafe: false);
        if (Plain.Contains(extension)) return TextProtection.Plain;
        return TextProtection.Unreadable($"WpfStudio cannot tell where the string literals of {(extension.Length == 0 ? "this file" : extension + " files")} are", endIsSafe: true);
    }

    private static TextSpan[] Spans(IReadOnlyList<SourceRange> ranges) => ranges.Select(range => new TextSpan(range.Start, range.Start + range.Length)).ToArray();
}
