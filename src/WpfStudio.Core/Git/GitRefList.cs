using System.Globalization;

namespace WpfStudio.Core.Git;

public enum GitRefKind { Local, Remote, Tag }

/// <summary>A branch or tag as <c>git for-each-ref</c> lists it, with its upstream and how far it is ahead or behind it.</summary>
public sealed record GitRefInfo(string FullName, GitRefKind Kind, string Commit, string? Upstream, string Track, string Date, string Subject, bool IsHead)
{
    /// <summary>The short name: <c>main</c>, <c>origin/main</c> or <c>v1.0</c>.</summary>
    public string Name => Kind switch
    {
        GitRefKind.Local => FullName["refs/heads/".Length..],
        GitRefKind.Remote => FullName["refs/remotes/".Length..],
        _ => FullName["refs/tags/".Length..]
    };

    /// <summary>For a remote branch, its remote (<c>origin</c>); otherwise empty.</summary>
    public string Remote => Kind == GitRefKind.Remote ? Name.Split('/', 2)[0] : "";
    /// <summary>For a remote branch, its name on the remote (<c>feature/x</c> of <c>origin/feature/x</c>).</summary>
    public string RemoteBranch => Kind == GitRefKind.Remote && Name.Contains('/') ? Name.Split('/', 2)[1] : Name;
    public bool IsLocal => Kind == GitRefKind.Local;
    public bool IsRemote => Kind == GitRefKind.Remote;
    public bool IsTag => Kind == GitRefKind.Tag;
    public string ShortCommit => Commit[..Math.Min(8, Commit.Length)];
    public string RelativeDate => DateTimeOffset.TryParse(Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? GitText.Relative(date) : Date;
    public string KindText => Kind switch { GitRefKind.Local => "Branch", GitRefKind.Remote => "Remote branch", _ => "Tag" };
    /// <summary>The upstream and tracking state, such as "origin/main · ahead 2"; empty for a branch without one.</summary>
    public string UpstreamText => Upstream is null ? "" : Upstream + (Track.Length > 0 ? " · " + Track : "");
    public string Details => (IsHead ? "Current · " : "") + (UpstreamText.Length > 0 ? UpstreamText + " · " : "") + RelativeDate + " · " + Subject;
}

public static class GitRefList
{
    /// <summary>The format <see cref="Parse"/> reads, for <c>git for-each-ref</c>.</summary>
    public const string Format = "--format=%(refname)%00%(objectname)%00%(upstream:short)%00%(upstream:track,nobracket)%00%(committerdate:iso-strict)%00%(subject)%00%(HEAD)";

    /// <summary>Branches, remote branches and tags, one per line, skipping each remote's symbolic HEAD.</summary>
    public static IReadOnlyList<GitRefInfo> Parse(string text)
    {
        var refs = new List<GitRefInfo>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.TrimEnd('\r').Split('\0');
            if (fields.Length < 7) continue;
            var name = fields[0];
            GitRefKind kind;
            if (name.StartsWith("refs/heads/", StringComparison.Ordinal)) kind = GitRefKind.Local;
            else if (name.StartsWith("refs/remotes/", StringComparison.Ordinal)) kind = GitRefKind.Remote;
            else if (name.StartsWith("refs/tags/", StringComparison.Ordinal)) kind = GitRefKind.Tag;
            else continue;
            if (kind == GitRefKind.Remote && name.EndsWith("/HEAD", StringComparison.Ordinal)) continue;
            refs.Add(new(name, kind, fields[1], fields[2].Length == 0 ? null : fields[2], fields[3] == "gone" ? "gone from the remote" : fields[3], fields[4], fields[5], fields[6] == "*"));
        }
        return refs;
    }

    /// <summary>Line counts per path from <c>git diff --numstat -z</c>; a binary file counts as one changed line.</summary>
    public static IReadOnlyDictionary<string, int> ParseNumstat(string text)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var records = text.Split('\0');
        for (var index = 0; index < records.Length; index++)
        {
            var parts = records[index].TrimStart('\n').Split('\t', 3);
            if (parts.Length < 3) continue;
            var path = parts[2];
            if (path.Length == 0)
            {
                index += 2;
                if (index >= records.Length) break;
                path = records[index];
            }
            var lines = int.TryParse(parts[0], out var added) && int.TryParse(parts[1], out var deleted) ? added + deleted : 1;
            counts[path] = counts.TryGetValue(path, out var existing) ? existing + lines : lines;
        }
        return counts;
    }
}
