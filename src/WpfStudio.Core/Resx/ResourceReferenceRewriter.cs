using System.Text.RegularExpressions;

namespace WpfStudio.Core.Resx;

/// <summary>The generated class a moved string is read through: its namespace, name, assembly and whether XAML may use it.</summary>
public sealed record ResourceClassReference(string Namespace, string ClassName, string AssemblyName, bool IsPublic)
{
    public string FullName => Namespace.Length == 0 ? ClassName : $"{Namespace}.{ClassName}";
}

/// <summary>
/// Replaces a string literal by a read of the generated resource property, in C# (<c>Strings.Key</c>, with the using
/// directive it needs) and in XAML (<c>{x:Static p:Strings.Key}</c>, with the namespace declaration it needs).
/// </summary>
public static partial class ResourceReferenceRewriter
{
    private const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>
    /// The C# text with <paramref name="literal"/> replaced by the property. A class named <c>Resources</c> is qualified by its
    /// last namespace part (<c>Properties.Resources.Key</c>) or in full, because inside a WPF element <c>Resources</c> alone is the
    /// element's resource dictionary. Other classes are imported with a using directive unless the file is already inside their
    /// namespace or imports it.
    /// </summary>
    public static string RewriteCSharp(string text, TextSpan literal, ResourceClassReference target, string property)
    {
        var namespaces = NamespacePattern().Matches(text).Select(match => match.Groups[1].Value).ToArray();
        bool Within(string ns) => namespaces.Any(declared => declared == ns || declared.StartsWith(ns + ".", StringComparison.Ordinal));
        string reference;
        string? usingToAdd = null;
        if (target.ClassName == "Resources")
        {
            int dot = target.Namespace.LastIndexOf('.');
            var parent = dot < 0 ? "" : target.Namespace[..dot];
            reference = target.Namespace.Length == 0 ? $"global::{target.ClassName}.{property}"
                : dot > 0 && Within(parent) ? $"{target.Namespace[(dot + 1)..]}.{target.ClassName}.{property}"
                : $"global::{target.FullName}.{property}";
        }
        else
        {
            reference = $"{target.ClassName}.{property}";
            if (target.Namespace.Length != 0 && !Within(target.Namespace) && !Imports(text, target.Namespace)) usingToAdd = target.Namespace;
        }
        var result = string.Concat(text.AsSpan(0, literal.Start), reference, text.AsSpan(literal.End));
        return usingToAdd is null ? result : AddUsing(result, usingToAdd);
    }

    private static bool Imports(string text, string ns) =>
        Regex.IsMatch(text, @"^\s*(global\s+)?using\s+" + Regex.Escape(ns) + @"\s*;", RegexOptions.Multiline);

    /// <summary>Adds <c>using ns;</c> after the file's last using directive, or above everything else when it has none.</summary>
    public static string AddUsing(string text, string ns)
    {
        var newLine = ResxFile.DetectNewLine(text);
        var usings = UsingPattern().Matches(text);
        // Only directives above the first namespace or type count: a using inside a namespace block is indented and scoped to it.
        var firstDeclaration = DeclarationPattern().Match(text);
        var last = usings.Where(match => !firstDeclaration.Success || match.Index < firstDeclaration.Index).LastOrDefault();
        if (last is not null)
        {
            int lineEnd = text.IndexOf('\n', last.Index);
            int at = lineEnd < 0 ? text.Length : lineEnd + 1;
            var line = $"using {ns};";
            return lineEnd < 0 ? text + newLine + line : text.Insert(at, line + newLine);
        }
        // Above the first line that is not a comment, a blank line or a #directive (a file header comment stays first).
        int position = 0;
        while (position < text.Length)
        {
            int lineEnd = text.IndexOf('\n', position);
            var line = (lineEnd < 0 ? text[position..] : text[position..lineEnd]).Trim();
            if (line.Length != 0 && !line.StartsWith("//", StringComparison.Ordinal) && !line.StartsWith('#')) break;
            if (lineEnd < 0)
            {
                position = text.Length;
                break;
            }
            position = lineEnd + 1;
        }
        return text.Insert(position, $"using {ns};{newLine}{newLine}");
    }

    /// <summary>
    /// The XAML text with the attribute value at <paramref name="value"/> replaced by <c>{x:Static prefix:Class.Property}</c>. The
    /// root element gets an xmlns for the class's namespace (with its assembly when it is not <paramref name="xamlAssembly"/>)
    /// unless one already maps it, and an xmlns for the XAML language namespace if it has none.
    /// </summary>
    public static string RewriteXaml(string text, TextSpan value, ResourceClassReference target, string property, string xamlAssembly)
    {
        var root = RootStartTag(text) ?? throw new InvalidOperationException("The file has no root element.");
        var declarations = XmlnsPattern().Matches(text[root.Start..root.End]).ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value, StringComparer.Ordinal);
        bool sameAssembly = target.AssemblyName.Equals(xamlAssembly, StringComparison.OrdinalIgnoreCase);
        string clr = $"clr-namespace:{target.Namespace}" + (sameAssembly ? "" : $";assembly={target.AssemblyName}");
        // A prefix an element inside declares again means something else there, so the root's mapping is only used, and a new
        // prefix only chosen, when no other element declares it.
        var elsewhere = XmlnsPattern().Matches(text[root.End..]).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        string? prefix = declarations.FirstOrDefault(pair => !elsewhere.Contains(pair.Key) && SameClrNamespace(pair.Value, target, sameAssembly)).Key;
        string? xPrefix = declarations.FirstOrDefault(pair => !elsewhere.Contains(pair.Key) && pair.Value == XamlNamespace).Key;
        var taken = new HashSet<string>(declarations.Keys.Concat(elsewhere), StringComparer.Ordinal);
        var additions = new List<string>();
        if (xPrefix is null)
        {
            xPrefix = taken.Contains("x") ? FreePrefix("xaml", taken) : "x";
            additions.Add($"xmlns:{xPrefix}=\"{XamlNamespace}\"");
            taken.Add(xPrefix);
        }
        if (prefix is null)
        {
            prefix = FreePrefix("p", taken);
            additions.Add($"xmlns:{prefix}=\"{clr}\"");
        }
        var replacement = $"{{{xPrefix}:Static {prefix}:{target.ClassName}.{property}}}";
        var result = string.Concat(text.AsSpan(0, value.Start), replacement, text.AsSpan(value.End));
        if (additions.Count == 0) return result;
        // The value is inside or after the root start tag, and the declarations go before that tag's end, so offsets before it hold.
        int insertAt = value.Start < root.End ? root.End - (root.SelfClosing ? 2 : 1) + (replacement.Length - value.Length) : root.End - (root.SelfClosing ? 2 : 1);
        var separator = AttributeSeparator(text, root);
        return result.Insert(insertAt, string.Concat(additions.Select(addition => separator + addition)));
    }

    private static bool SameClrNamespace(string declaration, ResourceClassReference target, bool sameAssembly)
    {
        if (!declaration.StartsWith("clr-namespace:", StringComparison.Ordinal)) return false;
        var parts = declaration["clr-namespace:".Length..].Split(';');
        if (parts[0].Trim() != target.Namespace) return false;
        var assembly = parts.Skip(1).Select(part => part.Trim()).FirstOrDefault(part => part.StartsWith("assembly=", StringComparison.Ordinal))?["assembly=".Length..];
        return sameAssembly ? assembly is null || assembly.Length == 0 || assembly.Equals(target.AssemblyName, StringComparison.OrdinalIgnoreCase)
            : assembly is not null && assembly.Equals(target.AssemblyName, StringComparison.OrdinalIgnoreCase);
    }

    private static string FreePrefix(string preferred, IReadOnlySet<string> taken)
    {
        if (!taken.Contains(preferred)) return preferred;
        foreach (var candidate in new[] { "res", "strings" }) if (!taken.Contains(candidate)) return candidate;
        for (int n = 2; ; n++) if (!taken.Contains("res" + n)) return "res" + n;
    }

    /// <summary>A new line indented like the root's last attribute when its attributes stand on lines of their own, else a space.</summary>
    private static string AttributeSeparator(string text, (int Start, int End, bool SelfClosing) root)
    {
        var tag = text[root.Start..root.End];
        int lastNewLine = tag.LastIndexOf('\n');
        if (lastNewLine < 0) return " ";
        int i = lastNewLine + 1;
        while (i < tag.Length && tag[i] is ' ' or '\t') i++;
        // The closing ">" on its own line: copy the indentation of the line above it.
        if (i < tag.Length && tag[i] is '>' or '/')
        {
            int previous = tag.LastIndexOf('\n', Math.Max(0, lastNewLine - 1));
            if (previous < 0) return " ";
            int j = previous + 1;
            while (j < tag.Length && tag[j] is ' ' or '\t') j++;
            return ResxFile.DetectNewLine(text) + tag[(previous + 1)..j];
        }
        return ResxFile.DetectNewLine(text) + tag[(lastNewLine + 1)..i];
    }

    private static (int Start, int End, bool SelfClosing)? RootStartTag(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            int lt = text.IndexOf('<', i);
            if (lt < 0) return null;
            if (string.CompareOrdinal(text, lt, "<!--", 0, 4) == 0)
            {
                int end = text.IndexOf("-->", lt, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 3;
                continue;
            }
            if (lt + 1 < text.Length && text[lt + 1] is '?' or '!')
            {
                int end = text.IndexOf('>', lt);
                i = end < 0 ? text.Length : end + 1;
                continue;
            }
            // The tag ends at the first ">" outside quotes.
            char quote = '\0';
            for (int j = lt + 1; j < text.Length; j++)
            {
                if (quote != '\0')
                {
                    if (text[j] == quote) quote = '\0';
                    continue;
                }
                if (text[j] is '"' or '\'') quote = text[j];
                else if (text[j] == '>') return (lt, j + 1, text[j - 1] == '/');
            }
            return null;
        }
        return null;
    }

    [GeneratedRegex(@"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline)]
    private static partial Regex NamespacePattern();

    [GeneratedRegex(@"^[ \t]*(?:global[ \t]+)?using[ \t]+(?:static[ \t]+)?[\w.= \t]+;[ \t]*\r?$", RegexOptions.Multiline)]
    private static partial Regex UsingPattern();

    [GeneratedRegex(@"^[ \t]*(?:\[|namespace\b|(?:(?:public|internal|private|protected|sealed|static|abstract|partial|file|readonly|unsafe)\s+)*(?:class|struct|record|interface|enum|delegate)\b)", RegexOptions.Multiline)]
    private static partial Regex DeclarationPattern();

    [GeneratedRegex("xmlns:([\\w.-]+)\\s*=\\s*[\"']([^\"']*)[\"']")]
    private static partial Regex XmlnsPattern();
}
