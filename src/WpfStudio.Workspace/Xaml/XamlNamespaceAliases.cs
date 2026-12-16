using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlInspections;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>Finds <c>xmlns:alias</c> declarations that nothing in the document uses, and removes them.</summary>
internal static class XamlNamespaceAliases
{
    private const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    public static IEnumerable<Finding> Inspect(IReadOnlyList<Element> elements, string text, CancellationToken token) =>
        Unused(elements, text, token).Select(attribute => new Finding("XAMLNS001", $"The namespace alias '{Alias(attribute)}' is never used.",
            attribute.NameStart, attribute.ValueEnd + 1 - attribute.NameStart, "Info"));

    public static IEnumerable<XamlCodeAction> GetCodeActions(IReadOnlyList<Element> elements, string path, string text, int position, long version, CancellationToken token)
    {
        if (!elements.Any(element => element.Attributes.Any(attribute => IsAlias(attribute) && At(attribute, position)))) yield break;
        var unused = Unused(elements, text, token).ToArray();
        if (unused.FirstOrDefault(attribute => At(attribute, position)) is not { } selected) yield break;
        yield return Action($"Remove unused namespace alias '{Alias(selected)}'", path, text, version, [Removal(text, selected)]);
        if (unused.Length > 1)
            yield return Action($"Remove all {unused.Length} unused namespace aliases", path, text, version, unused.Select(attribute => Removal(text, attribute)));
    }

    private static bool At(XamlSyntax.Attribute attribute, int position) => position >= attribute.NameStart && position <= attribute.ValueEnd + 1;
    private static bool IsAlias(XamlSyntax.Attribute attribute) => attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal);
    private static string Alias(XamlSyntax.Attribute attribute) => attribute.Name["xmlns:".Length..];

    private static IEnumerable<XamlSyntax.Attribute> Unused(IReadOnlyList<Element> elements, string text, CancellationToken token)
    {
        // Prefixes are also named without a colon, in mc:Ignorable and its relatives.
        HashSet<string>? listed = null;
        foreach (var attribute in elements.SelectMany(element => element.Attributes).Where(IsAlias))
        {
            token.ThrowIfCancellationRequested();
            // The ones every new file starts with are left alone: they go unused in half of all files, and come back with the next one.
            if (attribute.Value.Text is Presentation or Language or Design or Compatibility) continue;
            listed ??= elements.SelectMany(element => element.Attributes)
                .Where(candidate => SplitName(candidate.Name) is { Prefix.Length: > 0 } name && candidate.Owner.LookupNamespace(name.Prefix) == Compatibility)
                .SelectMany(candidate => candidate.Value.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToHashSet(StringComparer.Ordinal);
            if (!listed.Contains(Alias(attribute)) && !IsMentioned(text, Alias(attribute))) yield return attribute;
        }
    }

    // Prefixes stand in element and attribute names, in markup extensions, and in plain values such as TargetType and property
    // paths. Any "alias:" counts, wherever it is: commented-out markup too, which would no longer work once put back.
    private static bool IsMentioned(string text, string alias)
    {
        for (int at = text.IndexOf(alias, StringComparison.Ordinal); at >= 0; at = text.IndexOf(alias, at + 1, StringComparison.Ordinal))
        {
            int after = at + alias.Length;
            if (after < text.Length && text[after] == ':' && (at == 0 || !(char.IsLetterOrDigit(text[at - 1]) || text[at - 1] is '_' or '-' or '.' or ':'))) return true;
        }
        return false;
    }
}
