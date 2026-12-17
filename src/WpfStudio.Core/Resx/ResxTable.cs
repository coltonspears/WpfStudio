namespace WpfStudio.Core.Resx;

/// <summary>
/// One resource across a family: its neutral entry and its value in each culture. A null culture value means the culture
/// file has no entry, so the resource manager falls back to the neutral value.
/// </summary>
public sealed record ResxRow(string Name, int Order, ResxEntry? Neutral, IReadOnlyDictionary<string, string?> Translations)
{
    public bool IsString => Neutral?.IsString ?? true;
    public string NeutralValue => Neutral?.Value ?? "";
    public string Comment => Neutral?.Comment ?? "";
    /// <summary>True for a string some culture has no value for, which shows in that culture's language as the neutral text.</summary>
    public bool IsMissingTranslation => IsString && Translations.Values.Any(string.IsNullOrEmpty);
    public bool IsMultiLine => NeutralValue.Contains('\n') || Translations.Values.Any(value => value?.Contains('\n') == true);
}

/// <summary>The rows of a family's table: neutral entries in file order, then names that only culture files have.</summary>
public static class ResxTable
{
    public static IReadOnlyList<ResxRow> Build(ResxFile? neutral, IReadOnlyList<(string Culture, ResxFile? File)> cultures)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in neutral?.Entries ?? []) if (seen.Add(entry.Name)) names.Add(entry.Name);
        foreach (var (_, file) in cultures)
            foreach (var entry in file?.Entries ?? []) if (seen.Add(entry.Name)) names.Add(entry.Name);
        var rows = new List<ResxRow>(names.Count);
        for (int i = 0; i < names.Count; i++)
        {
            var name = names[i];
            var translations = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (culture, file) in cultures) translations[culture] = file?.Find(name)?.Value;
            rows.Add(new(name, i, neutral?.Find(name), translations));
        }
        return rows;
    }

    /// <summary>Whether <paramref name="row"/> passes a filter: the text is found in its name, its values or its comment, ignoring case.</summary>
    public static bool Matches(ResxRow row, string filter, bool missingOnly)
    {
        if (missingOnly && !row.IsMissingTranslation) return false;
        if (filter.Length == 0) return true;
        return row.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || row.NeutralValue.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || row.Comment.Contains(filter, StringComparison.OrdinalIgnoreCase) || row.Translations.Values.Any(value => value?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true);
    }
}
