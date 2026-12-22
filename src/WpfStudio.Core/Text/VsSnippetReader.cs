using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WpfStudio.Core.Text;

/// <summary>What one snippet file gave: its snippets, and a sentence for each part that was skipped.</summary>
public sealed record SnippetFileResult(IReadOnlyList<CodeSnippet> Snippets, IReadOnlyList<string> Problems);

/// <summary>
/// Reads Visual Studio <c>.snippet</c> files into <see cref="CodeSnippet"/> bodies: the header's title, shortcut, description and
/// snippet types, literal and object declarations with their defaults, and the code with <c>$end$</c> and <c>$selected$</c>.
/// Functions other than <c>ClassName()</c>, imports and references are not supported: a field with a function keeps its default.
/// </summary>
public static class VsSnippetReader
{
    /// <summary>Generous for a snippet; it keeps a stray large file from being held in memory.</summary>
    public const int MaximumCharacters = 1_000_000;

    /// <summary>Reads a file's text. Never throws for bad content: a file that cannot be read gives no snippets and one problem.</summary>
    public static SnippetFileResult Read(string xml, SnippetSource source, string file)
    {
        XDocument document;
        try
        {
            // No DTD: a snippet file needs none, and one could expand entities without bound or reach for other files.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, MaxCharactersInDocument = MaximumCharacters };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException exception)
        {
            return new([], [$"not valid XML ({exception.Message})"]);
        }
        var root = document.Root;
        IEnumerable<XElement> snippets = root?.Name.LocalName switch
        {
            "CodeSnippets" => Children(root, "CodeSnippet"),
            "CodeSnippet" => [root],
            _ => []
        };
        if (root is null || root.Name.LocalName is not ("CodeSnippets" or "CodeSnippet"))
            return new([], [$"not a Visual Studio snippet file: the root element is <{root?.Name.LocalName}>, not <CodeSnippets>"]);
        var result = new List<CodeSnippet>();
        var problems = new List<string>();
        var index = 0;
        foreach (var element in snippets)
        {
            index++;
            var snippet = ReadSnippet(element, source, file, out var problem);
            if (snippet is not null) result.Add(snippet);
            if (problem is not null) problems.Add($"snippet {index} ({Text(Child(Child(element, "Header"), "Title")) ?? "untitled"}): {problem}");
        }
        if (index == 0) problems.Add("the file holds no <CodeSnippet> element");
        return new(result, problems);
    }

    private static CodeSnippet? ReadSnippet(XElement element, SnippetSource source, string file, out string? problem)
    {
        problem = null;
        var header = Child(element, "Header");
        var body = Child(element, "Snippet");
        var code = Child(body, "Code");
        if (code is null)
        {
            problem = "it has no <Code> element";
            return null;
        }
        var language = code.Attribute("Language")?.Value.Trim() ?? "";
        var extension = ExtensionFor(language);
        if (extension is null)
        {
            problem = $"the language '{language}' is not supported; use csharp, xaml or xml";
            return null;
        }
        var types = Children(Child(header, "SnippetTypes"), "SnippetType").Select(type => type.Value.Trim()).ToArray();
        bool expansion = types.Length == 0 || types.Contains("Expansion", StringComparer.OrdinalIgnoreCase);
        bool surround = types.Contains("SurroundsWith", StringComparer.OrdinalIgnoreCase);
        if (!expansion && !surround)
        {
            problem = $"its type ({string.Join(", ", types)}) is not supported; use Expansion or SurroundsWith";
            return null;
        }
        var delimiter = code.Attribute("Delimiter")?.Value is { Length: 1 } single ? single[0] : '$';
        var literals = new Dictionary<string, Literal>(StringComparer.Ordinal);
        foreach (var declaration in Child(body, "Declarations")?.Elements() ?? [])
        {
            if (declaration.Name.LocalName is not ("Literal" or "Object")) continue;
            var id = Text(Child(declaration, "ID"))?.Trim();
            if (id is not { Length: > 0 } || id.IndexOfAny(['=', '$', delimiter]) >= 0 || id is "end" or "selected") continue;
            var editable = !string.Equals(declaration.Attribute("Editable")?.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase);
            // A default cannot hold the field marker; a dollar sign in one is dropped.
            var @default = (Text(Child(declaration, "Default")) ?? "").Replace("$", "", StringComparison.Ordinal).ReplaceLineEndings(" ");
            var function = Text(Child(declaration, "Function"))?.Trim() ?? "";
            literals[id] = new(@default, editable, function.Equals("ClassName()", StringComparison.Ordinal));
        }
        var title = Text(Child(header, "Title"))?.Trim() ?? "";
        var shortcut = Text(Child(header, "Shortcut"))?.Trim() ?? "";
        if (title.Length == 0) title = shortcut.Length > 0 ? shortcut : Path.GetFileNameWithoutExtension(file);
        var text = (code.Value ?? "").ReplaceLineEndings("\n");
        var converted = ToBody(text, delimiter, literals);
        if (surround && !converted.Contains("$selected$", StringComparison.Ordinal))
        {
            surround = false;
            if (!expansion)
            {
                problem = "it is of type SurroundsWith but its code has no $selected$";
                return null;
            }
        }
        return new CodeSnippet(shortcut, title, extension, converted)
        {
            Source = source, File = file, Description = Text(Child(header, "Description"))?.Trim() ?? "", IsExpansion = expansion, IsSurround = surround
        };
    }

    private sealed record Literal(string Default, bool Editable, bool ClassName);

    /// <summary>The snippet catalog's syntax for Visual Studio code: declared fields become <c>$id=default$</c> once, then <c>$id$</c>.</summary>
    private static string ToBody(string code, char delimiter, IReadOnlyDictionary<string, Literal> literals)
    {
        var body = new StringBuilder(code.Length + 32);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Literal(string text) => body.Append(text.Replace("$", "$$", StringComparison.Ordinal));
        for (var i = 0; i < code.Length; i++)
        {
            if (code[i] != delimiter)
            {
                Literal(code[i].ToString());
                continue;
            }
            var close = code.IndexOf(delimiter, i + 1);
            if (close < 0)
            {
                Literal(code[i..]);
                break;
            }
            var token = code[(i + 1)..close];
            i = close;
            if (token.Length == 0) Literal(delimiter.ToString());
            else if (token is "end" or "selected") body.Append('$').Append(token).Append('$');
            else if (!literals.TryGetValue(token, out var literal)) Literal(delimiter + token + delimiter);
            else if (literal.ClassName) body.Append("$classname$");
            else if (!literal.Editable) Literal(literal.Default);
            else if (seen.Add(token)) body.Append('$').Append(token).Append('=').Append(literal.Default).Append('$');
            else body.Append('$').Append(token).Append('$');
        }
        return body.ToString();
    }

    /// <summary>XML snippets are offered in XAML files, the only XML this editor has snippets for.</summary>
    internal static string? ExtensionFor(string language) => language.ToLowerInvariant() switch
    {
        "csharp" or "c#" or "cs" or ".cs" => ".cs",
        "xaml" or "xml" or ".xaml" => ".xaml",
        _ => null
    };

    private static XElement? Child(XElement? parent, string name) => parent?.Elements().FirstOrDefault(element => element.Name.LocalName == name);
    private static IEnumerable<XElement> Children(XElement? parent, string name) => parent?.Elements().Where(element => element.Name.LocalName == name) ?? [];
    private static string? Text(XElement? element) => element?.Value;
}
