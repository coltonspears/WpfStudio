using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.Core.Wpf;

/// <summary>
/// Declares a design data file as a view's design-time DataContext: <paramref name="Source"/> is written as the file's
/// <c>d:DesignData</c> Source, relative to the view, or from the project folder when it starts with a slash.
/// </summary>
public sealed record XamlDesignDataFileRequest(string Path, string Text, long Version, string Source);

public static partial class XamlDesignDataEditService
{
    /// <summary>
    /// The Source of the design data file the view's root declares as its <c>d:DataContext</c>, written as
    /// <c>{d:DesignData Source=…}</c>; null when it declares none or something else.
    /// </summary>
    public static string? DesignDataSource(string text)
    {
        try
        {
            var root = XamlPropertySourceDocument.Parse(text).Elements[0];
            XNamespace design = Design;
            if (root.Xml.Attribute(design + "DataContext") is not { } attribute) return null;
            return DesignDataSourceOf(attribute);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// Prepares the reviewable edit that makes the view's <c>d:DataContext</c> read <paramref name="request"/>'s file. A
    /// declaration already reading that file needs no edit (the result's edit is empty); one reading anything else is
    /// replaced, which the review shows.
    /// </summary>
    public static XamlPropertyEditResult CreateFileEdit(XamlDesignDataFileRequest request)
    {
        if (request is null || request.Text is null || string.IsNullOrWhiteSpace(request.Path)) return Fail("The view's source text and path are required.");
        if (string.IsNullOrWhiteSpace(request.Source) || request.Source.IndexOfAny(['"', '\'', '{', '}', ',', '<', '>', '&', '\\']) >= 0 || !request.Source.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            return Fail("The design data file must be a .xaml file whose path has no quotes, braces, commas or backslashes.");
        try
        {
            var document = XamlPropertySourceDocument.Parse(request.Text);
            var root = document.Elements[0];
            if (root.Xml.Name.LocalName is "ResourceDictionary" or "Application")
                return Fail("This XAML file is a resource dictionary or the application, not a view, so it takes no DataContext.");
            XNamespace design = Design, compatibility = Compatibility;
            if (root.Xml.Elements().Any(child => child.Name.Namespace == design && child.Name.LocalName.EndsWith(".DataContext", StringComparison.Ordinal)))
                return Fail("This view sets its design-time DataContext in a property element. Change it by hand to read the captured file.");
            string hash = DocumentStore.Hash(Encoding.UTF8.GetBytes(request.Text));
            var existing = root.Attributes.FirstOrDefault(attribute => attribute.Xml.Name == design + "DataContext");
            if (existing is not null)
            {
                string designPrefix = root.Xml.GetPrefixOfNamespace(design) ?? "d";
                string value = "{" + designPrefix + ":DesignData Source=" + Quote(request.Source) + "}";
                if (string.Equals(DesignDataSourceOf(existing.Xml), request.Source, StringComparison.OrdinalIgnoreCase))
                    return new(new DocumentEdits(request.Path, request.Version, [], hash), "The view already reads this design data file.");
                return new(new DocumentEdits(request.Path, request.Version, [new TextEdit(existing.ValueStart, existing.ValueEnd - existing.ValueStart, Escape(value, existing.Quote))], hash),
                    "Replaces the view's design-time DataContext with the captured data file. The declaration is ignored when the application is built and run.");
            }

            var prefixes = root.Xml.Attributes().Where(attribute => attribute.IsNamespaceDeclaration)
                .ToDictionary(attribute => attribute.Name.LocalName == "xmlns" ? "" : attribute.Name.LocalName, attribute => attribute.Value, StringComparer.Ordinal);
            var added = new List<(string Name, string Value)>();
            string Prefix(string uri, params string[] preferred)
            {
                if (prefixes.Where(pair => pair.Key.Length > 0 && pair.Value == uri).Select(pair => pair.Key).Order(StringComparer.Ordinal).FirstOrDefault() is { } found) return found;
                string chosen = preferred.FirstOrDefault(candidate => !prefixes.ContainsKey(candidate))
                    ?? Enumerable.Range(2, 64).Select(number => preferred[0] + number).First(candidate => !prefixes.ContainsKey(candidate));
                prefixes[chosen] = uri;
                added.Add(("xmlns:" + chosen, uri));
                return chosen;
            }
            string d = Prefix(Design, "d", "design");
            string mc = Prefix(Compatibility, "mc", "compat");
            var edits = new List<TextEdit>();
            // Without mc:Ignorable the build would try to resolve the design namespace and fail.
            var ignorable = root.Attributes.FirstOrDefault(attribute => attribute.Xml.Name == compatibility + "Ignorable");
            if (ignorable is null) added.Add((mc + ":Ignorable", d));
            else if (!ignorable.Xml.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(d, StringComparer.Ordinal))
                edits.Add(new TextEdit(ignorable.ValueEnd, 0, (string.IsNullOrWhiteSpace(ignorable.Xml.Value) ? "" : " ") + d));
            added.Add((d + ":DataContext", "{" + d + ":DesignData Source=" + Quote(request.Source) + "}"));
            var last = root.Attributes.LastOrDefault();
            string separator = last is not null && request.Text[last.LeadingStart..last.Start] is var leading && leading.Contains('\n', StringComparison.Ordinal) ? leading : " ";
            char quote = last?.Quote ?? '"';
            var text = new StringBuilder();
            foreach (var (name, value) in added) text.Append(separator).Append(name).Append('=').Append(quote).Append(Escape(value, quote)).Append(quote);
            edits.Add(new TextEdit(last?.End ?? root.NameEnd, 0, text.ToString()));
            return new(new DocumentEdits(request.Path, request.Version, [.. edits.OrderBy(edit => edit.Start)], hash),
                "Declares the captured data file as this view's design-time DataContext, so the designer draws the view with it and the editor checks bindings against its type. "
                + "The declaration is ignored when the application is built and run.");
        }
        catch (XmlException exception)
        {
            return Fail("The view's XAML could not be read: " + exception.Message);
        }
    }

    private static string? DesignDataSourceOf(XAttribute attribute)
    {
        var match = DesignDataPattern().Match(attribute.Value);
        if (!match.Success || attribute.Parent?.GetNamespaceOfPrefix(match.Groups["prefix"].Value)?.NamespaceName != Design) return null;
        return match.Groups["source"].Value.Trim().Trim('\'', '"').Trim();
    }

    /// <summary>
    /// An attribute value as text between <paramref name="quote"/> delimiters. A Source with a space is quoted with
    /// apostrophes, so in a single-quoted attribute they are written as <c>&amp;apos;</c>, which XML reads back as the
    /// apostrophe before the markup extension is parsed.
    /// </summary>
    private static string Escape(string value, char quote) => value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(quote.ToString(), quote == '\'' ? "&apos;" : "&quot;", StringComparison.Ordinal);

    /// <summary>A path with a space is quoted, as markup extension arguments are.</summary>
    private static string Quote(string source) => source.Contains(' ', StringComparison.Ordinal) ? "'" + source + "'" : source;

    [GeneratedRegex(@"^\s*\{\s*(?<prefix>[\w.-]+):DesignData(?:Extension)?\s+(?:Source\s*=\s*)?(?<source>'[^']*'|""[^""]*""|[^,}]+)\s*\}\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex DesignDataPattern();
}
