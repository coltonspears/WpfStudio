namespace WpfStudio.Core.Git;

/// <summary>
/// Git's rules for a new branch or tag name (<c>git check-ref-format --branch</c>), checked as the name is typed so the
/// action is only offered for a name Git will take. The message says what to change, in plain words.
/// </summary>
public static class GitRefNameRules
{
    /// <summary>What Git would refuse about <paramref name="name"/>; null when it is acceptable. An empty name is a problem too.</summary>
    /// <param name="existing">Names already in use (local branches for a branch, tags for a tag); a match is refused.</param>
    /// <param name="kind">"branch" or "tag", used in the message.</param>
    public static string? Problem(string? name, IEnumerable<string>? existing = null, string kind = "branch")
    {
        if (string.IsNullOrEmpty(name)) return $"Enter a {kind} name.";
        if (name.StartsWith('-')) return "A name cannot start with a hyphen.";
        if (name == "@") return "\"@\" on its own is not allowed.";
        if (name == "HEAD") return "\"HEAD\" is reserved by Git.";
        foreach (var c in name)
        {
            if (c < 0x20 || c == 0x7F) return "A name cannot contain control characters.";
            if (c == ' ') return "A name cannot contain spaces. Use - or / instead.";
            if (c is '~' or '^' or ':' or '?' or '*' or '[' or '\\') return $"A name cannot contain \"{c}\".";
        }
        if (name.Contains("..", StringComparison.Ordinal)) return "A name cannot contain \"..\".";
        if (name.Contains("@{", StringComparison.Ordinal)) return "A name cannot contain \"@{\".";
        if (name.StartsWith('/') || name.EndsWith('/') || name.Contains("//", StringComparison.Ordinal)) return "Each part between slashes must have text; a name cannot start or end with \"/\".";
        if (name.EndsWith('.')) return "A name cannot end with \".\".";
        foreach (var part in name.Split('/'))
        {
            if (part.StartsWith('.')) return "No part of a name can start with \".\".";
            if (part.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) return "No part of a name can end with \".lock\".";
        }
        if (existing?.Any(other => string.Equals(other, name, StringComparison.OrdinalIgnoreCase)) == true)
            return $"A {kind} named \"{name}\" already exists.";
        return null;
    }
}
