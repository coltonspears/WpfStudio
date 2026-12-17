using System.Globalization;

namespace WpfStudio.Core.Git;

/// <summary>One stash: its reflog selector (<c>stash@{0}</c>), commit, when it was made, and what it holds.</summary>
public sealed record GitStash(string Selector, string Id, string Date, string Subject, IReadOnlyList<string> Files)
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
    public string FilesText => Files.Count == 1 ? "1 file" : $"{Files.Count} files";
    public string Details => (Branch.Length > 0 ? "On " + Branch + " · " : "") + RelativeDate + " · " + FilesText;
}

public static class GitStashes
{
    /// <summary>The format <see cref="Parse"/> reads, for <c>git stash list</c> with <c>--name-only --diff-merges=first-parent</c>.</summary>
    public const string ListFormat = "--format=%x01%gd%x00%H%x00%cI%x00%gs%x00";

    /// <summary>
    /// Parses <c>git stash list</c> in <see cref="ListFormat"/>: a record per stash starting with \x01, then the names of the tracked
    /// files it changed, one per line. Untracked files saved with the stash are not listed by Git here.
    /// </summary>
    public static IReadOnlyList<GitStash> Parse(string text)
    {
        var stashes = new List<GitStash>();
        foreach (var record in text.Split('\x01', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\0');
            if (fields.Length < 5) continue;
            var files = fields[4].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            stashes.Add(new(fields[0].Trim(), fields[1].Trim(), fields[2].Trim(), fields[3], files));
        }
        return stashes;
    }
}
