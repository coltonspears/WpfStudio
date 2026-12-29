using WpfStudio.Core.Text;

namespace WpfStudio.Core.Git;

/// <summary>A web page that shows lines of a file as they were committed, and which lines those are there.</summary>
public sealed record GitLineLink(string Url, int FirstLine, int LastLine)
{
    /// <param name="remote">The repository's page.</param>
    /// <param name="commit">The commit whose version of the file is linked, so that later commits do not move the lines away.</param>
    /// <param name="relativePath">The file's path in the repository.</param>
    /// <param name="committed">The file's text in that commit.</param>
    /// <param name="text">The text now, whose lines may have moved since.</param>
    /// <param name="firstLine">The first line in <paramref name="text"/>, counted from 1.</param>
    /// <param name="lastLine">The last line in <paramref name="text"/>.</param>
    public static GitLineLink Create(GitRemote remote, string commit, string relativePath, string committed, string text, int firstLine, int lastLine)
    {
        var (first, last) = CommittedLines(committed, text, firstLine, lastLine);
        return new(remote.FileUrl(commit, relativePath, first, lastLine: last), first, last);
    }

    /// <summary>Where lines of a text were in the committed version of it.</summary>
    public static (int First, int Last) CommittedLines(string committed, string text, int firstLine, int lastLine)
    {
        // The working copy may have other line endings than the commit.
        var places = LineAnchors.Follow(text.ReplaceLineEndings("\n"), committed.ReplaceLineEndings("\n"), [firstLine, lastLine]);
        int first = Math.Max(1, places[0]);
        return (first, Math.Max(first, places[1]));
    }
}
