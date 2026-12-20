namespace WpfStudio.Contracts;

/// <summary>
/// An on-demand search for literal values written again and again in the solution's XAML. <paramref name="ProjectPath"/> limits which
/// files occurrences are reported in; resources are looked for across the whole solution. A value is reported when it is written at
/// least <paramref name="MinimumOccurrences"/> times, or twice when it equals a resource those places can already reach.
/// </summary>
public sealed record XamlRepeatedValuesRequest(long Generation, IReadOnlyList<XamlDocumentOverlay> Overlays, string? ProjectPath = null,
    int MinimumOccurrences = 4, int MaximumGroups = 300);

/// <summary>
/// One place a repeated value is written. <paramref name="Start"/> and <paramref name="Length"/> are the attribute value's span (the
/// element's name for a style candidate) in the text whose hash is <paramref name="TextHash"/>; <paramref name="Text"/> is that value as
/// written. <paramref name="Excluded"/> says why no target can take it, such as an element that already has its own Style.
/// </summary>
public sealed record XamlRepeatedValueOccurrence(string Path, string? ProjectName, int Line, int Column, int Start, int Length, string Property,
    string Element, string Text, string TextHash, string? Excluded = null);

/// <summary>An occurrence a target cannot take, by its index in the group's occurrences, and why.</summary>
public sealed record XamlRepeatedValueExclusion(int Occurrence, string Reason);

/// <summary>
/// Where a group's literals can point: an existing resource (<paramref name="ExistingKey"/> set) or a dictionary a new resource is
/// written to. <paramref name="Keys"/> are the keys that dictionary already holds, which a new key must avoid; <paramref name="Excluded"/>
/// the occurrences a StaticResource could not reach from there. <paramref name="Dynamic"/> is true when the existing resource is used as
/// a DynamicResource somewhere, so its uses should stay dynamic. For a new resource, <paramref name="Shadows"/> are the dictionaries a
/// lookup at some occurrences searches before this one: a key one of them holds would mean that resource there, not the new one.
/// </summary>
public sealed record XamlRepeatedValueTarget(string Id, string Label, string? Path, IReadOnlyList<string> Keys, IReadOnlyList<XamlRepeatedValueExclusion> Excluded,
    string? ExistingKey = null, bool Dynamic = false, IReadOnlyList<XamlRepeatedValueShadow>? Shadows = null)
{
    /// <summary>The occurrences where <paramref name="key"/> would find another resource than a new one written here, and why.</summary>
    public IEnumerable<XamlRepeatedValueExclusion> ShadowedBy(string? key)
    {
        if (ExistingKey is not null || string.IsNullOrWhiteSpace(key)) yield break;
        key = key.Trim();
        foreach (var shadow in Shadows ?? [])
            if (shadow.Keys.Contains(key))
                foreach (var occurrence in shadow.Occurrences)
                    yield return new(occurrence, $"Here '{key}' already means the resource in {shadow.Where}, which a StaticResource finds first.");
    }
}

/// <summary>
/// A dictionary that a lookup at <paramref name="Occurrences"/> searches before a target's, described as <paramref name="Where"/>, and the
/// keys it holds itself (a dictionary it merges is a shadow of its own).
/// </summary>
public sealed record XamlRepeatedValueShadow(string Where, IReadOnlyList<string> Keys, IReadOnlyList<int> Occurrences);

/// <summary>
/// One repeated value. <paramref name="Kind"/> is one of <see cref="XamlRepeatedValueKinds"/>; <paramref name="Value"/> its normalised
/// form, by which the group was made, and <paramref name="Display"/> how the group shows it. <paramref name="ResourceKey"/> names an
/// existing resource of that value that some occurrences can reach, declared at <paramref name="ResourcePath"/>:<paramref name="ResourceLine"/>.
/// A style candidate (<see cref="XamlRepeatedValueKinds.Style"/>) has <paramref name="TargetType"/> and its <c>Name=Value</c>
/// <paramref name="Properties"/>, and an occurrence per element.
/// </summary>
public sealed record XamlRepeatedValueGroup(string Id, string Kind, string Value, string Display, IReadOnlyList<XamlRepeatedValueOccurrence> Occurrences,
    string SuggestedKey, IReadOnlyList<XamlRepeatedValueTarget> Targets, string? ResourceKey = null, string? ResourcePath = null, int ResourceLine = 0,
    string? TargetType = null, IReadOnlyList<string>? Properties = null);

/// <summary>What a repeated-values search found and what it looked at. <paramref name="Limits"/> names inputs it could not see.</summary>
public sealed record XamlRepeatedValuesResult(long Generation, bool Accepted, IReadOnlyList<XamlRepeatedValueGroup> Groups, int XamlFiles, int Projects,
    long ElapsedMilliseconds, bool Truncated = false, IReadOnlyList<string>? Limits = null, string? Status = null);

/// <summary>
/// Turns the chosen occurrences of <paramref name="Group"/> into resource references: to the existing resource of target
/// <paramref name="TargetId"/>, or to a new one called <paramref name="Key"/> written there. <paramref name="Overlays"/> are the open buffers,
/// which stand in for their files. It changes no file; the edit goes to the change review.
/// </summary>
public sealed record XamlRepeatedValueEditRequest(XamlRepeatedValueGroup Group, IReadOnlyList<int> Occurrences, string TargetId, string? Key, bool Dynamic,
    IReadOnlyList<XamlDocumentOverlay> Overlays);

/// <summary>The kinds of <see cref="XamlRepeatedValueGroup"/>, and the refactorings offered at the caret for a literal that equals a resource.</summary>
public static class XamlRepeatedValueKinds
{
    public const string Color = "Color", Thickness = "Thickness", CornerRadius = "CornerRadius", FontSize = "FontSize", FontFamily = "FontFamily",
        Duration = "Duration", Size = "Size", Style = "Style";

    /// <summary>"Use resource 'Key'" at the caret is offered as this prefix and the key; the worker applies it.</summary>
    public const string UseResourcePrefix = "UseResource:";
    /// <summary>"Use resource 'Key' everywhere (n)" is offered as this prefix, the group's kind and value, and the key; the shell applies it from a fresh search.</summary>
    public const string UseResourceEverywherePrefix = "UseResourceEverywhere:";
    public static IReadOnlyList<string> All { get; } = [Color, Thickness, CornerRadius, FontSize, FontFamily, Duration, Size, Style];

    /// <summary>How a kind is named in a list.</summary>
    public static string Title(string kind) => kind switch
    {
        Color => "Color", Thickness => "Thickness", CornerRadius => "Corner radius", FontSize => "Font size", FontFamily => "Font family",
        Duration => "Duration", Size => "Size", Style => "Style candidate", _ => kind
    };

    /// <summary>The kind for "everywhere": <c>UseResourceEverywhere:Kind|Value|Key</c>.</summary>
    public static string Everywhere(string kind, string value, string key) => UseResourceEverywherePrefix + kind + "|" + value + "|" + key;

    /// <summary>Reads what <see cref="Everywhere"/> wrote, or null for any other refactoring kind.</summary>
    public static (string Kind, string Value, string Key)? ParseEverywhere(string refactoringKind)
    {
        if (!refactoringKind.StartsWith(UseResourceEverywherePrefix, StringComparison.Ordinal)) return null;
        var parts = refactoringKind[UseResourceEverywherePrefix.Length..].Split('|');
        // A value cannot hold '|' in the kinds searched (numbers, colours, durations, font names), and a key never does.
        return parts.Length == 3 ? (parts[0], parts[1], parts[2]) : null;
    }
}
