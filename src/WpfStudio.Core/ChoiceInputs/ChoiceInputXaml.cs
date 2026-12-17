namespace WpfStudio.Core.ChoiceInputs;

/// <summary>Typed XAML element names, checked as they are typed: what Wrap in can put around an element.</summary>
public static class ChoiceInputXaml
{
    /// <summary>
    /// Why the typed text is not an element name, such as <c>Border</c> or <c>local:Card</c>; null when it is one or nothing is
    /// typed. Whether the type exists is the refactoring's to find, with the file's namespaces.
    /// </summary>
    public static string? ContainerProblem(string? text)
    {
        var name = (text ?? "").Trim();
        if (name.Length == 0) return null;
        if (name[0] == '<' || name[^1] == '>') return $"Type the element's name without < and >, such as {name.Trim('<', '>', '/', ' ')}.";
        if (name.Any(char.IsWhiteSpace)) return "Type only the element's name, such as Border. Set its attributes after it is added.";
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon != name.LastIndexOf(':')) return "An element name has one prefix at most, such as local:Card.";
        var prefix = colon < 0 ? "" : name[..colon];
        var local = colon < 0 ? name : name[(colon + 1)..];
        if (colon >= 0 && !IsName(prefix)) return $"“{prefix}” is not a namespace prefix. A prefix is a name declared with xmlns, such as local.";
        if (local.Contains('.', StringComparison.Ordinal) && IsName(local.Replace(".", "", StringComparison.Ordinal))) return $"{local} names a property, not an element. Choose a container such as Border or Grid.";
        if (!IsName(local)) return $"“{local}” is not an element name. It starts with a letter and holds letters, digits and underscores.";
        return null;
    }

    private static bool IsName(string text) =>
        text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') && text.All(c => char.IsLetterOrDigit(c) || c is '_' or '-');
}
