using System.Globalization;

namespace WpfStudio.Core.Git;

/// <summary>One stash: its reflog selector (<c>stash@{0}</c>), commit, when it was made, and what it holds.</summary>
/// <param name="Files">The tracked files it changed, then the new ones it holds.</param>
/// <param name="NewFilesId">The commit in which Git keeps the files that were not tracked, or null when there were none.</param>
/// <param name="NewFiles">How many of <paramref name="Files"/> were not tracked.</param>
public sealed record GitStash(string Selector, string Id, string Date, string Subject, IReadOnlyList<string> Files, string? NewFilesId = null, int NewFiles = 0)
{
    /// <summary>The branch it was made on, read from Git's subject ("On main: …" or "WIP on main: …").</summary>
    public string Branch
    {
        get
        {
            var text = Subject.StartsWith("WIP on ", StringComparison.Ordinal) ? Subject[7..] : Subject.StartsWith("On ", StringComparison.Ordinal) ? Subject[3..] : "";
            var colon = text.IndexOf(": ", StringComparison.Ordinal);
            return colon > 0 ? text[..colon] : "";
        }
    }

    /// <summary>The message given when stashing, or the commit Git named for a stash made without one.</summary>
    public string Message
    {
        get
        {
            var colon = Subject.IndexOf(": ", StringComparison.Ordinal);
            var message = colon >= 0 && Branch.Length > 0 ? Subject[(colon + 2)..] : Subject;
            return Subject.StartsWith("WIP on ", StringComparison.Ordinal) ? "Work in progress · " + message : message;
        }
    }

    public string RelativeDate => DateTimeOffset.TryParse(Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? GitText.Relative(date) : Date;
    public string FilesText => (Files.Count == 1 ? "1 file" : $"{Files.Count} files") + (NewFiles == 0 ? "" : NewFiles == Files.Count ? ", new" : $", {NewFiles} new");
    public string Details => (Branch.Length > 0 ? "On " + Branch + " · " : "") + RelativeDate + " · " + FilesText;
}

public static class GitStashes
{
    /// <summary>The format <see cref="Parse"/> reads, for <c>git stash list</c> with <c>--name-only --diff-merges=first-parent</c>.</summary>
    public const string ListFormat = "--format=%x01%gd%x00%H%x00%cI%x00%gs%x00%P%x00";

    /// <summary>
    /// Parses <c>git stash list</c> in <see cref="ListFormat"/>: a record per stash starting with \x01, then the names of the tracked
    /// files it changed, one per line. Git does not list the untracked files saved with a stash here: see <see cref="WithNewFiles"/>.
    /// </summary>
    public static IReadOnlyList<GitStash> Parse(string text)
    {
        var stashes = new List<GitStash>();
        foreach (var record in text.Split('\x01', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\0');
            if (fields.Length < 6) continue;
            var parents = fields[4].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var files = fields[5].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            stashes.Add(new(fields[0].Trim(), fields[1].Trim(), fields[2].Trim(), fields[3], files, parents.Length > 2 ? parents[2] : null));
        }
        return stashes;
    }

    /// <summary>
    /// Adds the new files of the stashes that have some, read from <c>git diff-tree --root -r --name-only --stdin</c> given each
    /// <see cref="GitStash.NewFilesId"/>: every commit's ID on a line of its own, then its files.
    /// </summary>
    public static IReadOnlyList<GitStash> WithNewFiles(IReadOnlyList<GitStash> stashes, string text)
    {
        var wanted = stashes.Where(stash => stash.NewFilesId is not null).Select(stash => stash.NewFilesId!).ToHashSet(StringComparer.Ordinal);
        var files = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        List<string>? current = null;
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (wanted.Contains(line)) files[line] = current = [];
            else current?.Add(line);
        }
        return [.. stashes.Select(stash => stash.NewFilesId is { } id && files.TryGetValue(id, out var added) ? stash with { Files = [.. stash.Files, .. added], NewFiles = added.Count } : stash)];
    }
}
