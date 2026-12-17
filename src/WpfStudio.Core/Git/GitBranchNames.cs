namespace WpfStudio.Core.Git;

/// <summary>
/// Git's rules for a branch name, the ones <c>git check-ref-format --branch</c> applies, with the reason in words. Git
/// stays the judge when a branch is created; this says what is wrong while the name is typed, where Git only says "not valid".
/// </summary>
public static class GitBranchNames
{
    /// <summary>
    /// What Git would refuse about <paramref name="name"/>, as a sentence to show beside it; null when the name is fine or
    /// nothing has been typed. <paramref name="existing"/> are the local branches, which a new one can neither repeat nor nest under.
    /// </summary>
    public static string? Problem(string? name, IEnumerable<string>? existing = null)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (name.Contains(' ', StringComparison.Ordinal)) return $"A branch name cannot contain a space. Try {name.Trim().Replace(' ', '-')}.";
        foreach (char character in name)
        {
            if (character < ' ' || character == '\u007f') return "A branch name cannot contain a tab or another control character.";
            if (character is '~' or '^' or ':' or '?' or '*' or '[' or '\\') return $"A branch name cannot contain {character}.";
        }
        if (name[0] == '-') return "A branch name cannot start with a hyphen.";
        if (name == "@") return "A branch cannot be named @.";
        if (name == "HEAD") return "A branch cannot be named HEAD.";
        if (name.Contains("@{", StringComparison.Ordinal)) return "A branch name cannot contain @{.";
        if (name.Contains("..", StringComparison.Ordinal)) return "A branch name cannot contain two dots in a row.";
        if (name[0] == '/' || name[^1] == '/') return "A branch name cannot start or end with a slash.";
        if (name.Contains("//", StringComparison.Ordinal)) return "A branch name cannot contain two slashes in a row.";
        if (name[^1] == '.') return "A branch name cannot end with a dot.";
        foreach (string part in name.Split('/'))
        {
            if (part[0] == '.') return $"No part of a branch name can start with a dot: {part}.";
            if (part.EndsWith(".lock", StringComparison.Ordinal)) return $"No part of a branch name can end with .lock: {part}.";
        }
        foreach (string branch in existing ?? [])
        {
            if (branch.Length == 0) continue;
            if (branch == name) return $"The branch {branch} already exists. Switch to it in the list above.";
            // A branch is kept under its name as a path, and a path cannot be a file and a folder at once. Names that differ
            // only in capital letters are left to Git, which knows whether the repository's file system tells them apart.
            if (name.StartsWith(branch + "/", StringComparison.Ordinal)) return $"{branch} is a branch, so no branch can be named under {branch}/.";
            if (branch.StartsWith(name + "/", StringComparison.Ordinal)) return $"Branches are named under {name}/, such as {branch}, so {name} cannot be a branch itself.";
        }
        return null;
    }
}
