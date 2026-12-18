namespace WpfStudio.Core.ChoiceInputs;

/// <summary>
/// What the Git pane suggests while a name is typed, from lists it has already read: the folders new branch names start with,
/// and the authors to search history by.
/// </summary>
public static class ChoiceInputGit
{
    /// <summary>Folders many teams name branches under, offered after the repository's own.</summary>
    public static IReadOnlyList<string> CommonBranchFolders { get; } = ["feature/", "bugfix/", "hotfix/", "release/"];

    /// <summary>
    /// The folders the repository's branches are named under (<c>feature/</c> for <c>feature/login</c>, <c>users/ana/</c> for
    /// <c>users/ana/spike</c>), the most used first, then the common ones it does not use yet. A new branch name can start with
    /// one and still be typed freely; the dropdown completes the folder as it is typed.
    /// </summary>
    public static IReadOnlyList<string> BranchFolders(IEnumerable<string> branches, int limit = 12)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var branch in branches)
        {
            var slash = (branch ?? "").Trim().LastIndexOf('/');
            if (slash <= 0) continue;
            var folder = branch!.Trim()[..(slash + 1)];
            counts[folder] = counts.GetValueOrDefault(folder) + 1;
        }
        return [.. counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key)
            .Concat(CommonBranchFolders.Where(folder => !counts.Keys.Contains(folder, StringComparer.OrdinalIgnoreCase)))
            .Take(Math.Max(0, limit))];
    }

    /// <summary>
    /// The authors of the commits the history has loaded, the most frequent first and then by name, each once: what the author
    /// search offers, so a name is chosen as Git has it rather than guessed. Blank authors are left out.
    /// </summary>
    public static IReadOnlyList<string> Authors(IEnumerable<string> commitAuthors, int limit = 50) =>
        [.. commitAuthors.Select(author => (author ?? "").Trim()).Where(author => author.Length > 0)
            .GroupBy(author => author, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Key).Take(Math.Max(0, limit))];
}
