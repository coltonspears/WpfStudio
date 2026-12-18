using System.Text.RegularExpressions;

namespace WpfStudio.Core.Xaml.TemplateCopy;

/// <summary>Suggests and checks the key of a copied template or style against the keys its dictionary already holds.</summary>
public static partial class TemplateCopyKeys
{
    [GeneratedRegex(@"^\{\s*(?:[\w.-]+:)?Type\s+(?:TypeName\s*=\s*)?(?:[\w.-]+:)?([\w.]+)\s*\}$")]
    private static partial Regex TypeKeyPattern();

    /// <summary>How a dictionary lists the implicit style of <paramref name="typeName"/> among its keys.</summary>
    public static string ImplicitKey(string typeName) => "{x:Type " + typeName + "}";

    /// <summary>
    /// A key written <c>{x:Type p:Button}</c> or a TargetType written <c>p:Button</c> reduced to <c>{x:Type Button}</c>, so the
    /// same type written with another prefix still counts as the same key. Other keys come back unchanged.
    /// </summary>
    public static string Normalize(string key)
    {
        key = key.Trim();
        return TypeKeyPattern().Match(key) is { Success: true } match ? ImplicitKey(match.Groups[1].Value) : key;
    }

    /// <summary><c>ButtonTemplate1</c>, or the first numbered name after it that <paramref name="existing"/> does not hold.</summary>
    public static string Suggest(string typeName, TemplateCopyKind kind, IEnumerable<string> existing)
    {
        var taken = existing.ToHashSet(StringComparer.Ordinal);
        string stem = typeName + (kind == TemplateCopyKind.Style ? "Style" : "Template");
        for (int number = 1; ; number++)
            if (!taken.Contains(stem + number)) return stem + number;
    }

    /// <summary>What is wrong with the key as typed, in words for the dialog; null when it can be used.</summary>
    public static string? Problem(string? key, bool implicitStyle, string typeName, IEnumerable<string> existing, string destination)
    {
        var keys = existing.Select(Normalize).ToHashSet(StringComparer.Ordinal);
        if (implicitStyle)
            return keys.Contains(ImplicitKey(typeName)) ? $"{destination} already has a style for every {typeName}. Give this one a key instead." : null;
        key = key?.Trim() ?? "";
        if (key.Length == 0) return "Enter a key.";
        if (key.StartsWith('{') || key.Any(character => char.IsWhiteSpace(character) || char.IsControl(character) || "{}<>&\"',=".Contains(character)))
            return "A key cannot contain spaces or the characters { } < > & \" ' , =";
        return keys.Contains(key) ? $"{destination} already has a resource '{key}'." : null;
    }
}
