using System.Diagnostics;
using System.Text;
using WpfStudio.Core.CodeMetrics;

namespace WpfStudio.Core.Tests;

/// <summary>
/// The Hotspots tab's change counts, parsed from the output of a real <c>git log</c> over a repository the test makes: file
/// names with spaces and letters outside ASCII, a merge, and a commit before the period. Every date is given with its offset and
/// every expectation is in Unix seconds, so the machine's time zone and culture do not matter.
/// </summary>
public sealed class CodeMetricGitLogTests : IDisposable
{
    private const long Second = 1767305045, Third = 1769904000, Fourth = 1772366400, First = 1588291200;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-CodeMetricGit-" + Guid.NewGuid().ToString("N"), "Repo Root");

    public CodeMetricGitLogTests()
    {
        Directory.CreateDirectory(_root);
        Git("init", "-q", "-b", "main", ".");
        Write("Old.cs", "old");
        Write("Ünïcode.cs", "one");
        Commit("2020-05-01T00:00:00+00:00", "First");
        Write(Path.Combine("Sub Dir", "My File.cs"), "two");
        Write("Ünïcode.cs", "two");
        Commit("2026-01-02T03:04:05+05:00", "Second");
        Git("checkout", "-q", "-b", "side");
        Write(Path.Combine("Sub Dir", "My File.cs"), "three");
        Commit("2026-02-01T00:00:00+00:00", "Third on a branch");
        Git("checkout", "-q", "main");
        Write("Ünïcode.cs", "four");
        Commit("2026-03-01T12:00:00+00:00", "Fourth");
        Git(["merge", "-q", "--no-ff", "--no-edit", "side"], "2026-03-02T00:00:00+00:00");
    }

    [Fact]
    public async Task OneLogOverThePeriodCountsCommitsPerFileWithoutMerges()
    {
        var since = new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var output = Git([.. CodeMetricGitLog.Arguments(since)]);
        // Git quotes such names in its usual output; -z leaves them as they are.
        Assert.Contains("Sub Dir/My File.cs\0", output, StringComparison.Ordinal);
        Assert.Contains("Ünïcode.cs\0", output, StringComparison.Ordinal);

        var history = CodeMetricGitLog.Parse(output, since);
        Assert.Equal(3, history.Commits);
        Assert.Equal(new CodeMetricFileChanges(2, Third), history.Files["Sub Dir/My File.cs"]);
        Assert.Equal(new CodeMetricFileChanges(2, Fourth), history.Files["Ünïcode.cs"]);
        Assert.False(history.Files.ContainsKey("Old.cs"));
        Assert.Equal(2, history.Files.Count);
        Assert.Equal(new CodeMetricFileChanges(2, Third), history.Find(_root, Path.Combine(_root, "Sub Dir", "My File.cs")));
        Assert.Equal(default, history.Find(_root, Path.Combine(Path.GetDirectoryName(_root)!, "Elsewhere.cs")));

        // Read as the IDE reads it, from Git's output stream.
        var streamed = await CodeMetricGitLog.ReadAsync(new StringReader(output), since, CancellationToken.None);
        Assert.Equal(history.Files.OrderBy(file => file.Key, StringComparer.Ordinal), streamed.Files.OrderBy(file => file.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void AllTimeCountsEveryCommitButTheMerge()
    {
        var history = CodeMetricGitLog.Parse(Git([.. CodeMetricGitLog.Arguments(null)]));
        Assert.Equal(4, history.Commits);
        Assert.Equal(new CodeMetricFileChanges(3, Fourth), history.Files["Ünïcode.cs"]);
        Assert.Equal(new CodeMetricFileChanges(1, First), history.Files["Old.cs"]);
        Assert.Equal(new CodeMetricFileChanges(2, Third), history.Files["Sub Dir/My File.cs"]);
        Assert.True(Second < Third);
    }

    [Fact]
    public void ThePeriodsAreMonthsBeforeNow()
    {
        var now = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.FromHours(-5));
        Assert.Equal(new DateTimeOffset(2026, 9, 17, 10, 0, 0, TimeSpan.FromHours(-5)), CodeMetricGitLog.Since(CodeMetricPeriod.ThreeMonths, now));
        Assert.Equal(new DateTimeOffset(2025, 12, 17, 10, 0, 0, TimeSpan.FromHours(-5)), CodeMetricGitLog.Since(CodeMetricPeriod.TwelveMonths, now));
        Assert.Null(CodeMetricGitLog.Since(CodeMetricPeriod.AllTime, now));
        Assert.Contains("--since=2025-12-17T15:00:00Z", CodeMetricGitLog.Arguments(CodeMetricGitLog.Since(CodeMetricPeriod.TwelveMonths, now)));
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Commit(string date, string message)
    {
        Git("add", "-A");
        Git(["commit", "-q", "-m", message], date);
    }

    private string Git(params string[] arguments) => Git(arguments, null);

    private string Git(string[] arguments, string? date)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = _root, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var argument in new[] { "-c", "user.name=Metrics Test", "-c", "user.email=metrics@example.invalid", "-c", "commit.gpgsign=false", "-c", "core.autocrlf=false" }.Concat(arguments))
            start.ArgumentList.Add(argument);
        if (date is not null)
        {
            start.Environment["GIT_AUTHOR_DATE"] = date;
            start.Environment["GIT_COMMITTER_DATE"] = date;
        }
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', arguments)}: {error.Result}");
        return output.Result;
    }

    public void Dispose()
    {
        var container = Path.GetDirectoryName(_root)!;
        if (!Directory.Exists(container)) return;
        foreach (var file in Directory.EnumerateFiles(container, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(container, recursive: true);
    }
}
