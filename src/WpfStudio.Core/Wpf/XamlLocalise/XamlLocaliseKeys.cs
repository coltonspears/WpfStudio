using WpfStudio.Core.Resx;

namespace WpfStudio.Core.Wpf.XamlLocalise;

/// <summary>A resource name for a text: a new one, or the existing name that already holds the same text.</summary>
public sealed record XamlLocaliseKey(string Key, bool UsesExisting);

/// <summary>
/// Names for the texts of one batch: suggested from the element's name and property (<c>SaveButton_Content</c>) or else from
/// the text's first words, valid as generated property names, and unique against the target .resx and within the batch. A
/// text the .resx already holds, character for character, keeps the name it has there.
/// </summary>
public static class XamlLocaliseKeys
{
    /// <summary>
    /// A name for each finding, in order; null for one that cannot move. With <paramref name="shareIdentical"/>, findings with the
    /// same text get the same name, so the .resx holds it once.
    /// </summary>
    public static IReadOnlyList<XamlLocaliseKey?> Suggest(IReadOnlyList<XamlLocaliseFinding> findings, IReadOnlyList<ResxEntry> existing, bool shareIdentical)
    {
        var taken = new HashSet<string>(existing.Select(entry => entry.Name), StringComparer.OrdinalIgnoreCase);
        var held = ExistingByText(existing);
        var shared = new Dictionary<string, string>(StringComparer.Ordinal);
        var keys = new XamlLocaliseKey?[findings.Count];
        for (int i = 0; i < findings.Count; i++)
        {
            var finding = findings[i];
            if (!finding.CanMove) continue;
            if (held.TryGetValue(finding.Text, out var existingKey))
            {
                keys[i] = new(existingKey, true);
                continue;
            }
            if (shareIdentical && shared.TryGetValue(finding.Text, out var sharedKey))
            {
                keys[i] = new(sharedKey, false);
                continue;
            }
            var key = Candidate(finding, taken);
            taken.Add(key);
            if (shareIdentical) shared[finding.Text] = key;
            keys[i] = new(key, false);
        }
        return keys;
    }

    /// <summary>The first name that holds each text in <paramref name="existing"/>, string entries only.</summary>
    public static IReadOnlyDictionary<string, string> ExistingByText(IReadOnlyList<ResxEntry> existing)
    {
        var held = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in existing) if (entry.IsString) held.TryAdd(entry.Value, entry.Name);
        return held;
    }

    /// <summary>
    /// <c>Name_Property</c> when the element has a name that makes a valid identifier with it, else the text's first words in
    /// Pascal case; numbered when <paramref name="taken"/> already has it (case ignored).
    /// </summary>
    public static string Candidate(XamlLocaliseFinding finding, IReadOnlySet<string> taken)
    {
        if (finding.ElementName.Length != 0)
        {
            var name = finding.ElementName + "_" + finding.Property.Replace('.', '_');
            if (ResxNames.Validate(name, [], stronglyTyped: true) is null)
            {
                if (!taken.Contains(name)) return name;
                for (int n = 2; ; n++) if (!taken.Contains(name + n)) return name + n;
            }
        }
        return ResxNames.Suggest(finding.Text, taken);
    }

    /// <summary>
    /// Why <paramref name="key"/> cannot hold <paramref name="text"/>, or null when it can. The rules and messages are those of
    /// Move to resource; on top, a name another text of the batch uses (<paramref name="others"/>: name and text of every other
    /// ticked row) is refused. <paramref name="usesExisting"/> is true when the .resx already holds this exact text under the name.
    /// </summary>
    public static string? Validate(string key, string text, IReadOnlyList<ResxEntry> existing, IEnumerable<(string Key, string Text)> others, out bool usesExisting)
    {
        usesExisting = existing.FirstOrDefault(entry => entry.Name == key) is { IsString: true } entry && entry.Value == text;
        if (usesExisting) return null;
        if (ResxEdits.InvalidCharacter(text) is { } invalid) return invalid;
        if (ResxNames.Validate(key, existing.Select(entry => entry.Name), stronglyTyped: true) is { } error) return error;
        foreach (var (otherKey, otherText) in others)
        {
            if (!otherKey.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            if (otherKey != key) return $"{otherKey} is the name of another text in this list; names differing only in case clash in generated code and in case-insensitive lookups.";
            if (otherText != text) return $"{key} is also the name of \"{Preview(otherText)}\" in this list. Give one of them another name.";
        }
        return null;
    }

    /// <summary>The text cut to 40 characters, with line breaks shown, for messages and the change review.</summary>
    public static string Preview(string text)
    {
        var shown = text.Replace("\r\n", "⏎").Replace('\n', '⏎').Replace('\r', '⏎');
        return shown.Length > 40 ? shown[..40] + "…" : shown;
    }
}
