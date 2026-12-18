using System.Globalization;

namespace WpfStudio.Core.Git.RebasePlan;

/// <summary>A rebase Git has in progress, read from its state folder (<c>rebase-merge</c>, or <c>rebase-apply</c> for one started without -i).</summary>
/// <param name="Branch">The branch being rebased, without <c>refs/heads/</c>; null for a detached HEAD.</param>
/// <param name="StoppedVerb">The todo command Git ran last (<c>pick</c>, <c>fixup</c>, …); null when Git does not say.</param>
/// <param name="StoppedId">The commit that command named.</param>
public sealed record RebasePlanProgress(string? Branch, string? OntoId, string? OriginalHeadId, string? StoppedVerb, string? StoppedId, int Done, int Total, bool IsInteractive, bool HasAutostash);

/// <summary>Why a rebase stopped.</summary>
public enum RebasePlanStopKind
{
    /// <summary>A commit did not apply cleanly; files have conflicts.</summary>
    Conflict,
    /// <summary>The change applied but Git could not make the commit, for example because signing failed or a hook refused it.</summary>
    CommitFailed,
    /// <summary>Stopped on purpose by an <c>edit</c> or <c>break</c> line (only in rebases started elsewhere).</summary>
    Paused
}

/// <summary>A rebase that is waiting: where it stopped and why.</summary>
public sealed record RebasePlanStop(RebasePlanProgress Progress, RebasePlanStopKind Kind, string? Subject, IReadOnlyList<string> ConflictedFiles, string Output = "")
{
    public string ShortId => Progress.StoppedId is { Length: >= 7 } id ? id[..7] : Progress.StoppedId ?? "";

    /// <summary>The commit, as "abc1234 “Subject”", or a general phrase when Git does not say which.</summary>
    public string CommitText => ShortId.Length == 0 ? "a commit" : Subject is { Length: > 0 } subject ? $"{ShortId} \u201c{subject}\u201d" : ShortId;

    public string StepText => Progress.Total > 0 ? $"Step {Progress.Done} of {Progress.Total}" : "";

    public string Description => Kind switch
    {
        RebasePlanStopKind.Conflict => $"Git stopped at {CommitText}: {(ConflictedFiles.Count == 1 ? "1 file has" : $"{ConflictedFiles.Count} files have")} conflicts. " +
                                       "Resolve and stage them, then Continue. Or skip this commit, or abort to put the branch back as it was.",
        RebasePlanStopKind.CommitFailed => $"Git applied {CommitText} but could not commit it, for example because signing failed or a hook refused it. " +
                                           "Fix the cause, then Continue, or abort to put the branch back as it was.",
        _ => $"The rebase is paused at {CommitText}. Continue when you are done, or abort to put the branch back as it was."
    };
}

/// <summary>Parses what Git prints and leaves on disk for a rebase, without running Git.</summary>
public static class RebasePlanParsing
{
    /// <summary>The <c>git log</c> format <see cref="ParseLog"/> reads: a record per commit starting with \x1e, its fields separated by NUL.</summary>
    public const string LogFormat = "--format=%x1e%H%x00%h%x00%an%x00%aI%x00%P%x00%m%x00%B";

    /// <summary>Parses <c>git log</c> in <see cref="LogFormat"/> (with <c>--cherry-mark</c>, <c>%m</c> is <c>=</c> for a change the other side has).</summary>
    public static IReadOnlyList<RebasePlanCommit> ParseLog(string text)
    {
        var commits = new List<RebasePlanCommit>();
        foreach (var record in text.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\0');
            if (fields.Length < 7 || fields[0].Trim().Length == 0) continue;
            var parents = fields[4].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            commits.Add(new(fields[0].Trim(), fields[1].Trim(), fields[2], fields[3].Trim(), RebasePlanText.Normalize(string.Join('\0', fields[6..])),
                parents, IsOnTarget: fields[5].Trim() == "="));
        }
        return commits;
    }

    /// <summary>
    /// Reads Git's rebase state through <paramref name="readFile"/>, which returns a state file's text or null when it is missing.
    /// <paramref name="interactive"/> is true for <c>rebase-merge</c> (every rebase -i and, since Git 2.26, most others) and false for <c>rebase-apply</c>.
    /// </summary>
    public static RebasePlanProgress ParseProgress(Func<string, string?> readFile, bool interactive)
    {
        var head = readFile("head-name")?.Trim();
        var branch = head is null || head == "detached HEAD" ? null : head.StartsWith("refs/heads/", StringComparison.Ordinal) ? head[11..] : head;
        var onto = NullIfEmpty(readFile("onto"));
        var original = NullIfEmpty(readFile("orig-head"));
        var autostash = readFile("autostash") is not null;
        if (!interactive)
            return new(branch, onto, original, null, NullIfEmpty(readFile("original-commit")), Number(readFile("next")), Number(readFile("last")), false, autostash);
        var (verb, id) = LastCommand(readFile("done"));
        var done = Number(readFile("msgnum"));
        var total = Number(readFile("end"));
        if (total == 0)
        {
            // Older Gits leave no counters; count the commands done and to do instead.
            done = Commands(readFile("done")).Count();
            total = done + Commands(readFile("git-rebase-todo")).Count();
        }
        return new(branch, onto, original, verb, id ?? NullIfEmpty(readFile("stopped-sha")), done, total, true, autostash);
    }

    /// <summary>The verb and commit of the last command in a todo or done list; options such as <c>-C</c> are skipped.</summary>
    public static (string? Verb, string? Id) LastCommand(string? text)
    {
        var line = Commands(text).LastOrDefault();
        if (line is null) return (null, null);
        var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var verb = Expand(words[0]);
        var id = words.Skip(1).FirstOrDefault(word => !word.StartsWith('-'));
        return verb is "pick" or "reword" or "edit" or "squash" or "fixup" or "drop" ? (verb, id) : (verb, null);
    }

    /// <summary>The commits the commands of a todo or done list name, in order, without options such as <c>-C</c>.</summary>
    public static IEnumerable<string> CommandIds(string? text)
    {
        foreach (var line in Commands(text))
        {
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (Expand(words[0]) is not ("pick" or "reword" or "edit" or "squash" or "fixup" or "drop")) continue;
            if (words.Skip(1).FirstOrDefault(word => !word.StartsWith('-')) is { } id) yield return id;
        }
    }

    private static IEnumerable<string> Commands(string? text) =>
        (text ?? "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#') && !line.StartsWith(';'));

    private static string Expand(string verb) => verb switch
    {
        "p" => "pick", "r" => "reword", "e" => "edit", "s" => "squash", "f" => "fixup", "x" => "exec", "b" => "break", "d" => "drop",
        "l" => "label", "t" => "reset", "m" => "merge", _ => verb
    };

    private static int Number(string? text) => int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;
    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
