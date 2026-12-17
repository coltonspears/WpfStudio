namespace WpfStudio.Core.Projects.UserSecrets;

/// <summary>
/// The rules a secret's key must follow so the configuration system reads it as intended. Keys are compared without regard to
/// case, as configuration compares them, and every message names keys only.
/// </summary>
public static class UserSecretsKeys
{
    /// <summary>The key as it will be stored: trimmed, with spaces around each ':' removed.</summary>
    public static string Normalize(string key) => string.Join(':', key.Trim().Split(':').Select(segment => segment.Trim()));

    /// <summary>Null when <paramref name="key"/> (normalized) can be added beside <paramref name="existing"/>; otherwise why not.</summary>
    /// <param name="ignore">A key of <paramref name="existing"/> to leave out of the comparison, such as the one being renamed.</param>
    public static string? Check(string key, IEnumerable<string> existing, string? ignore = null)
    {
        key = Normalize(key);
        if (key.Length == 0) return "Type a key.";
        if (key.Split(':').Any(segment => segment.Length == 0)) return $"'{key}' has an empty part: a key cannot start or end with ':' or hold '::'.";
        if (key.Any(char.IsControl)) return "A key cannot hold line breaks or other control characters.";
        foreach (var other in existing)
        {
            if (ignore is not null && string.Equals(other, ignore, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(other, key, StringComparison.OrdinalIgnoreCase)) return $"'{other}' is already a secret. Edit its value in the table instead.";
            if (other.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase))
                return $"'{key}' is already a section that holds '{other}'. A key cannot be both a value and a section; choose a key inside it or another name.";
            if (key.StartsWith(other + ":", StringComparison.OrdinalIgnoreCase))
                return $"'{other}' already holds a value, so '{key}' cannot be a key inside it. A key cannot be both a value and a section.";
        }
        return null;
    }
}
