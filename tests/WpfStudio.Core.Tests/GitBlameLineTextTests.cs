using WpfStudio.Core.Git;

namespace WpfStudio.Core.Tests;

public sealed class GitBlameLineTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Uncommitted = new('0', 40);

    private static BlameLine Line(char commit, string author = "Ada Lovelace", double daysAgo = 3, string summary = "Fix the parser") =>
        new(new string(commit, 40), author, "ada@example.invalid", Now.AddDays(-daysAgo), summary);

    [Fact]
    public void NoteNamesTheAuthorTheAgeAndTheSubject()
    {
        Assert.Equal("Ada Lovelace, 3 days ago · Fix the parser", GitBlameLineText.Note(Line('a'), Now));
        Assert.Equal("Ada Lovelace, 12 hours ago · Fix the parser", GitBlameLineText.Note(Line('a', daysAgo: 0.5), Now));
        Assert.Equal("Ada Lovelace, 2 years ago", GitBlameLineText.Note(Line('a', daysAgo: 800, summary: ""), Now));
        Assert.Equal("aaaaaaaa, just now · Fix the parser", GitBlameLineText.Note(Line('a', author: "", daysAgo: 0), Now));
    }

    [Fact]
    public void LinesNotCommittedSaySo()
    {
        var line = new BlameLine(Uncommitted, "Not Committed Yet", "not.committed.yet", Now, "Version of file.cs from file.cs");
        Assert.Equal("Not committed yet", GitBlameLineText.Note(line, Now));
        Assert.Equal("Not committed yet", GitBlameLineText.MarginText(line, TimeZoneInfo.Utc));
    }

    [Fact]
    public void MarginTextHasTheSameWidthForAnyAuthorAndDate()
    {
        var shortName = GitBlameLineText.MarginText(Line('a', author: "Ada"), TimeZoneInfo.Utc);
        var longName = GitBlameLineText.MarginText(Line('b', author: "Grace Brewster Murray Hopper", daysAgo: 400), TimeZoneInfo.Utc);
        Assert.Equal("Ada           2026-12-14", shortName);
        Assert.Equal("Grace Brews…  2025-11-12", longName);
        Assert.Equal(shortName.Length, longName.Length);
    }

    [Fact]
    public void MarginDateFollowsTheGivenTimeZone()
    {
        var late = new BlameLine(new string('c', 40), "Ada", "", new DateTimeOffset(2026, 12, 16, 23, 30, 0, TimeSpan.Zero), "");
        var east = TimeZoneInfo.CreateCustomTimeZone("Test east", TimeSpan.FromHours(2), "Test east", "Test east");
        Assert.EndsWith("2026-12-16", GitBlameLineText.MarginText(late, TimeZoneInfo.Utc));
        Assert.EndsWith("2026-12-17", GitBlameLineText.MarginText(late, east));
    }

    [Fact]
    public void RunsGroupConsecutiveLinesOfOneCommit()
    {
        var a = Line('a');
        var b = Line('b');
        var u = new BlameLine(Uncommitted, "Not Committed Yet", "", Now, "");
        IReadOnlyList<BlameLine> blame = [a, a, b, u, u, a];

        var runs = GitBlameLineText.Runs(blame);

        Assert.Equal([(1, 2, a.Commit), (3, 3, b.Commit), (4, 5, u.Commit), (6, 6, a.Commit)], runs.Select(run => (run.FirstLine, run.LastLine, run.Commit.Commit)));
        Assert.Equal([true, false, true, true, false, true], Enumerable.Range(1, 6).Select(line => GitBlameLineText.StartsRun(blame, line)));
        Assert.False(GitBlameLineText.StartsRun(blame, 7));
        Assert.Empty(GitBlameLineText.Runs([]));
    }

    [Fact]
    public void AgeBucketsRankCommitsFromNewestToOldest()
    {
        var commits = Enumerable.Range(0, 11).Select(index => Line((char)('a' + index), daysAgo: index * index * 30)).ToArray();
        var u = new BlameLine(Uncommitted, "Not Committed Yet", "", Now, "");
        IReadOnlyList<BlameLine> blame = [commits[10], .. commits, u];

        var buckets = GitBlameLineText.AgeBuckets(blame);

        Assert.Equal(blame.Count, buckets.Length);
        Assert.Equal(5, buckets[0]);
        Assert.Equal([0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5], buckets[1..12]);
        Assert.Equal(0, buckets[^1]);
        Assert.Equal([0, 0], GitBlameLineText.AgeBuckets([commits[3], commits[3]]));
        Assert.Equal([0, 5], GitBlameLineText.AgeBuckets([commits[1], commits[2]]));
    }

    [Fact]
    public void MarginIsOfferedForOrdinaryFilesOnly()
    {
        Assert.True(GitBlameLineText.AllowsMargin(2L * 1024 * 1024, 50_000));
        Assert.False(GitBlameLineText.AllowsMargin(2L * 1024 * 1024 + 1, 10));
        Assert.False(GitBlameLineText.AllowsMargin(10, 50_001));
    }

    [Fact]
    public async Task TogglesRoundTripAndFallBackToTheirDefaults()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudio-BlameLines-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, GitBlameLineSettings.FileName);
        try
        {
            var defaults = await GitBlameLineSettings.LoadAsync(path);
            Assert.True(defaults.ShowCurrentLine);
            Assert.False(defaults.ShowEveryLine);

            await new GitBlameLineSettings { ShowCurrentLine = false, ShowEveryLine = true }.SaveAsync(path);
            Assert.Equal(new GitBlameLineSettings { ShowCurrentLine = false, ShowEveryLine = true }, await GitBlameLineSettings.LoadAsync(path));

            await File.WriteAllTextAsync(path, "{ not json");
            Assert.Equal(new GitBlameLineSettings(), await GitBlameLineSettings.LoadAsync(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
