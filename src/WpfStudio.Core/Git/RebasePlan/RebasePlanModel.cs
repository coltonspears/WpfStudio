using System.Globalization;

namespace WpfStudio.Core.Git.RebasePlan;

/// <summary>What happens to one commit of an interactive rebase, as the form offers it.</summary>
public enum RebasePlanAction { Pick, Reword, Squash, Fixup, Drop }

/// <summary>A commit of the branch, as <c>git log</c> describes it, with what the form needs to warn about it.</summary>
/// <param name="Message">The full message, line endings normalised to LF.</param>
/// <param name="IsPushed">Reachable from a remote-tracking branch, so rewriting it needs a force push.</param>
/// <param name="IsOnTarget">Git found the same change already on the branch it rebases onto, so its own list would leave it out.</param>
public sealed record RebasePlanCommit(string Id, string ShortId, string Author, string Date, string Message, int ParentCount = 1, bool IsPushed = false, bool IsOnTarget = false)
{
    public string Subject => RebasePlanText.Subject(Message);
    public bool IsMerge => ParentCount > 1;
    public string RelativeDate => DateTimeOffset.TryParse(Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? GitText.Relative(date) : Date;
}

/// <summary>
/// One row of the plan. <paramref name="Message"/> is the message the user wrote for the commit this row starts: a reworded commit,
/// or the commit others are squashed into. Null keeps the message Git would make.
/// </summary>
public sealed record RebasePlanStep(RebasePlanCommit Commit, RebasePlanAction Action = RebasePlanAction.Pick, string? Message = null)
{
    public bool IsKept => Action != RebasePlanAction.Drop;
    public bool JoinsPrevious => Action is RebasePlanAction.Squash or RebasePlanAction.Fixup;
}

/// <summary>A commit of the result: a picked or reworded commit and the commits squashed or fixed up into it.</summary>
public sealed record RebasePlanGroup(RebasePlanStep Head, IReadOnlyList<RebasePlanStep> Members)
{
    public bool HasSquash => Members.Any(member => member.Action == RebasePlanAction.Squash);

    /// <summary>Whether the result's message is the user's to write: a reword, or a squash, whose messages Git would offer to edit.</summary>
    public bool EditsMessage => Head.Action == RebasePlanAction.Reword || HasSquash;

    /// <summary>The message Git would offer: the head's, followed by each squashed commit's, as Git joins them; fix-ups add nothing.</summary>
    public string DefaultMessage => HasSquash
        ? RebasePlanText.Join([Head.Commit.Message, .. Members.Where(member => member.Action == RebasePlanAction.Squash).Select(member => member.Commit.Message)])
        : RebasePlanText.Normalize(Head.Commit.Message);

    /// <summary>The message the resulting commit will have.</summary>
    public string Message => EditsMessage && Head.Message is { } written ? RebasePlanText.Normalize(written) : DefaultMessage;

    /// <summary>The result's message differs from the head's own, so the runner must supply it.</summary>
    public bool NeedsNewMessage => EditsMessage && !RebasePlanText.Same(Message, Head.Commit.Message);

    public IEnumerable<RebasePlanCommit> Sources => [Head.Commit, .. Members.Select(member => member.Commit)];
}

/// <summary>What the plan is checked against beyond its own rows.</summary>
/// <param name="Original">The commits in the order Git listed them, oldest first.</param>
/// <param name="BaseUnchanged">The commits stay on the commit they start from (the last N commits, or a target with nothing new), so an untouched prefix keeps its identity.</param>
public sealed record RebasePlanContext(IReadOnlyList<RebasePlanCommit> Original, bool BaseUnchanged = true, bool IsDirty = false, bool Autostash = false);

/// <summary>A commit the branch will have afterwards.</summary>
public sealed record RebasePlanResultCommit(string Subject, IReadOnlyList<RebasePlanCommit> Sources, bool IsRewritten)
{
    public string SourcesText => string.Join(" + ", Sources.Select(source => source.ShortId));
}

/// <summary>The branch after the plan runs, and why the plan cannot run yet.</summary>
public sealed record RebasePlanPreview(IReadOnlyList<RebasePlanResultCommit> Commits, int Rewritten, int Dropped, IReadOnlyList<RebasePlanCommit> PushedRewritten,
    IReadOnlyList<string> Warnings, IReadOnlyList<string> Problems)
{
    public bool NeedsForcePush => PushedRewritten.Count > 0;
    public bool CanStart => Problems.Count == 0;
    /// <summary>The first reason the plan cannot run, shown beside Start.</summary>
    public string? Problem => Problems.Count == 0 ? null : Problems[0];

    public string Summary
    {
        get
        {
            var text = $"{Commits.Count} commit{(Commits.Count == 1 ? "" : "s")} afterwards · {Rewritten} rewritten";
            return Dropped == 0 ? text : text + $" · {Dropped} dropped";
        }
    }
}

/// <summary>How a todo line uses its commit.</summary>
public enum RebasePlanTodoVerb { Pick, Fixup, FixupWithMessage, Drop }

/// <summary>
/// One line of the todo the runner hands Git. A line with a <paramref name="Message"/> names a copy of its commit that the runner
/// makes first with that message (same tree, parent and author), so the message reaches Git exactly as written, without an editor:
/// a reword becomes <c>pick copy</c> and a squash ends in <c>fixup -C copy</c>.
/// </summary>
public sealed record RebasePlanTodoLine(RebasePlanTodoVerb Verb, RebasePlanCommit Commit, string? Message = null);

/// <summary>The pure rules of the plan: grouping, checks, the preview, the todo and autosquash ordering.</summary>
public static class RebasePlanRules
{
    /// <summary>More commits than this are left to the command line; the list would not be readable anyway.</summary>
    public const int MaxCommits = 500;

    /// <summary>The kept rows, each pick or reword with the squashes and fix-ups that follow it. Leading squashes form no group.</summary>
    public static IReadOnlyList<RebasePlanGroup> Groups(IReadOnlyList<RebasePlanStep> steps)
    {
        var groups = new List<RebasePlanGroup>();
        RebasePlanStep? head = null;
        List<RebasePlanStep> members = [];
        foreach (var step in steps.Where(step => step.IsKept))
        {
            if (step.JoinsPrevious)
            {
                if (head is not null) members.Add(step);
                continue;
            }
            if (head is not null) groups.Add(new(head, members));
            head = step;
            members = [];
        }
        if (head is not null) groups.Add(new(head, members));
        return groups;
    }

    /// <summary>The group the row at <paramref name="index"/> starts, or null when it starts none (a squash, a fix-up or a drop).</summary>
    public static RebasePlanGroup? GroupStartedBy(IReadOnlyList<RebasePlanStep> steps, int index) =>
        index < 0 || index >= steps.Count || !steps[index].IsKept || steps[index].JoinsPrevious ? null
            : Groups(steps).FirstOrDefault(group => ReferenceEquals(group.Head, steps[index]));

    /// <summary>Why squash and fix-up are not offered for the row at <paramref name="index"/>; null when they are.</summary>
    public static string? JoinProblem(IReadOnlyList<RebasePlanStep> steps, int index) =>
        steps.Take(Math.Max(0, index)).Any(step => step.IsKept)
            ? null
            : "This is the first commit kept, so there is no earlier commit to combine it with. Move it down, or keep an earlier commit.";

    public static RebasePlanPreview Preview(IReadOnlyList<RebasePlanStep> steps, RebasePlanContext context)
    {
        var groups = Groups(steps);
        var original = context.Original;
        // Git keeps a commit as it is while everything before it is: the same commit, in the same place, unchanged, on the same base.
        var unchanged = 0;
        while (context.BaseUnchanged && unchanged < groups.Count && unchanged < original.Count)
        {
            var group = groups[unchanged];
            if (group.Members.Count > 0 || group.NeedsNewMessage || group.Head.Commit.Id != original[unchanged].Id) break;
            unchanged++;
        }
        var results = groups.Select((group, index) => new RebasePlanResultCommit(RebasePlanText.Subject(group.Message), [.. group.Sources], index >= unchanged)).ToList();
        var kept = new HashSet<string>(groups.Take(unchanged).Select(group => group.Head.Commit.Id), StringComparer.Ordinal);
        var dropped = steps.Count(step => !step.IsKept);
        var pushed = original.Where(commit => commit.IsPushed && !kept.Contains(commit.Id)).ToList();
        var problems = Problems(steps, context, results.Count - unchanged, dropped);
        var warnings = new List<string>();
        if (pushed.Count > 0)
            warnings.Add(pushed.Count == 1 ? $"{pushed[0].ShortId} is already pushed: rewriting it needs a force push afterwards."
                : $"{pushed.Count} of these commits are already pushed: rewriting them needs a force push afterwards.");
        var onTarget = original.Count(commit => commit.IsOnTarget);
        if (onTarget > 0)
            warnings.Add(onTarget == 1 ? "1 commit is already on the target, so it starts as Drop, as Git would leave it out."
                : $"{onTarget} commits are already on the target, so they start as Drop, as Git would leave them out.");
        if (context.IsDirty && context.Autostash) warnings.Add("Your uncommitted changes are stashed first and restored after the rebase.");
        return new(results, results.Count - unchanged, dropped, pushed, warnings, problems);
    }

    private static List<string> Problems(IReadOnlyList<RebasePlanStep> steps, RebasePlanContext context, int rewritten, int dropped)
    {
        var problems = new List<string>();
        if (steps.Count == 0)
        {
            problems.Add("There are no commits to rebase from here. Choose another starting point.");
            return problems;
        }
        if (steps.FirstOrDefault(step => step.Commit.IsMerge) is { } merge)
            problems.Add($"The range holds a merge commit ({merge.Commit.ShortId}). This form keeps history linear; rebase it from the command line with git rebase --rebase-merges.");
        if (!steps.Any(step => step.IsKept)) problems.Add("Every commit is dropped. Keep at least one commit.");
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            if (step.JoinsPrevious && JoinProblem(steps, index) is not null)
                problems.Add($"{step.Commit.ShortId} has no earlier commit to {(step.Action == RebasePlanAction.Squash ? "squash" : "fix up")} into. Pick it, or move it below another commit.");
        }
        foreach (var group in Groups(steps))
            if (group.EditsMessage && string.IsNullOrWhiteSpace(group.Message))
                problems.Add($"The message for {group.Head.Commit.ShortId} is empty. Write one.");
        if (context.IsDirty && !context.Autostash)
            problems.Add("There are uncommitted changes. Tick \u201cStash my changes first and restore them after\u201d, or commit them first.");
        if (problems.Count == 0 && context.BaseUnchanged && rewritten == 0 && dropped == 0)
            problems.Add("The plan does not change anything yet. Choose an action or move a commit.");
        return problems;
    }

    /// <summary>The todo for the plan, in the order Git runs it. Dropped commits are listed as drop lines, so nothing is missing from it.</summary>
    public static IReadOnlyList<RebasePlanTodoLine> Todo(IReadOnlyList<RebasePlanStep> steps)
    {
        var lines = new List<RebasePlanTodoLine>();
        var groups = Groups(steps);
        foreach (var group in groups)
        {
            var message = group.NeedsNewMessage ? group.Message : null;
            if (group.Members.Count == 0)
            {
                lines.Add(new(RebasePlanTodoVerb.Pick, group.Head.Commit, message));
                continue;
            }
            lines.Add(new(RebasePlanTodoVerb.Pick, group.Head.Commit));
            for (var index = 0; index < group.Members.Count; index++)
            {
                var last = index == group.Members.Count - 1;
                lines.Add(last && message is not null
                    ? new(RebasePlanTodoVerb.FixupWithMessage, group.Members[index].Commit, message)
                    : new(RebasePlanTodoVerb.Fixup, group.Members[index].Commit));
            }
        }
        lines.AddRange(steps.Where(step => !step.IsKept).Select(step => new RebasePlanTodoLine(RebasePlanTodoVerb.Drop, step.Commit)));
        return lines;
    }

    /// <summary>The todo text. <paramref name="commitFor"/> names the commit each line uses: the copy carrying a new message, else the commit.</summary>
    public static string TodoText(IReadOnlyList<RebasePlanTodoLine> lines, Func<RebasePlanTodoLine, string>? commitFor = null)
    {
        var text = new System.Text.StringBuilder();
        foreach (var line in lines)
        {
            var verb = line.Verb switch
            {
                RebasePlanTodoVerb.Pick => "pick", RebasePlanTodoVerb.Fixup => "fixup",
                RebasePlanTodoVerb.FixupWithMessage => "fixup -C", _ => "drop"
            };
            // Git reads only the verb and the commit; the subject is there for anyone who looks at the todo while it stops.
            text.Append(verb).Append(' ').Append(commitFor?.Invoke(line) ?? line.Commit.Id).Append(' ').Append(line.Commit.Subject).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>
    /// Moves every <c>fixup!</c> and <c>squash!</c> commit under the commit it names and sets its action, as
    /// <c>git rebase --autosquash</c> would: the subject after the prefixes matches an earlier commit's subject exactly, else the
    /// start of its id, else the start of its subject. Commits whose target is not earlier in the list stay where they are.
    /// </summary>
    public static IReadOnlyList<RebasePlanStep> AutoSquash(IReadOnlyList<RebasePlanStep> steps)
    {
        var result = new List<RebasePlanStep>();
        // The last row attached to each target, so later fix-ups for it line up in their own order after the earlier ones.
        var lastAttached = new Dictionary<RebasePlanStep, RebasePlanStep>(ReferenceEqualityComparer.Instance);
        foreach (var step in steps)
        {
            if (AutoSquashTarget(step.Commit.Subject) is not ({ } target, var action))
            {
                result.Add(step);
                continue;
            }
            var candidates = result.Where(other => AutoSquashTarget(other.Commit.Subject) is null).ToList();
            var match = candidates.FirstOrDefault(other => other.Commit.Subject == target)
                ?? (target.Length >= 4 && !target.Contains(' ', StringComparison.Ordinal) ? candidates.FirstOrDefault(other => other.Commit.Id.StartsWith(target, StringComparison.OrdinalIgnoreCase)) : null)
                ?? candidates.FirstOrDefault(other => other.Commit.Subject.StartsWith(target, StringComparison.Ordinal));
            if (match is null)
            {
                result.Add(step);
                continue;
            }
            var after = lastAttached.TryGetValue(match, out var previous) ? previous : match;
            var moved = step with { Action = action };
            result.Insert(result.IndexOf(after) + 1, moved);
            lastAttached[match] = moved;
        }
        return result;
    }

    /// <summary>The commit a <c>fixup!</c> or <c>squash!</c> subject names, without every repeated prefix, and the action its first prefix asks for.</summary>
    public static (string Target, RebasePlanAction Action)? AutoSquashTarget(string subject)
    {
        RebasePlanAction? action = null;
        var text = subject;
        while (true)
        {
            if (text.StartsWith("fixup! ", StringComparison.Ordinal))
            {
                action ??= RebasePlanAction.Fixup;
                text = text[7..];
            }
            else if (text.StartsWith("squash! ", StringComparison.Ordinal))
            {
                action ??= RebasePlanAction.Squash;
                text = text[8..];
            }
            else break;
        }
        text = text.Trim();
        return action is { } found && text.Length > 0 ? (text, found) : null;
    }
}

/// <summary>Commit message text as Git stores and joins it.</summary>
public static class RebasePlanText
{
    /// <summary>
    /// LF line endings, no blank lines before the text and no trailing white space, ending in one newline; empty stays empty. Lines
    /// starting with <c>#</c> are kept: the runner hands messages to Git verbatim, so nothing is taken for a comment.
    /// </summary>
    public static string Normalize(string message)
    {
        var text = message.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = text.Split('\n').Select(line => line.TrimEnd()).SkipWhile(line => line.Length == 0).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines.Count == 0 ? "" : string.Join('\n', lines) + "\n";
    }

    /// <summary>Messages one after another with a blank line between, as Git's squash leaves them once its comment lines are removed.</summary>
    public static string Join(IEnumerable<string> messages)
    {
        var parts = messages.Select(Normalize).Where(part => part.Length > 0).Select(part => part.TrimEnd('\n')).ToList();
        return parts.Count == 0 ? "" : string.Join("\n\n", parts) + "\n";
    }

    public static bool Same(string left, string right) => Normalize(left) == Normalize(right);

    /// <summary>The first non-blank line, as the commit list shows it.</summary>
    public static string Subject(string message) =>
        message.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? "";

    /// <summary>
    /// A comment character no line of <paramref name="messages"/> starts with. When Git commits after a stop it writes its own
    /// comment lines into the message and then removes every line starting with the comment character, which would also remove a
    /// message's own <c>#</c> lines; with this character only Git's lines go. <c>#</c>, Git's default, when it is free.
    /// </summary>
    public static char CommentCharFor(IEnumerable<string> messages)
    {
        var starts = new HashSet<char>(messages.SelectMany(message => message.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')).Where(line => line.Length > 0).Select(line => line[0]));
        return "#;@!%^&|:~".FirstOrDefault(candidate => !starts.Contains(candidate), '#');
    }

    /// <summary>
    /// The sequence editor Git runs instead of an editor: <c>cat "todo" &gt;</c>, to which Git appends the file it wants written. Git
    /// runs it with the POSIX shell it ships (Git for Windows included), and both sh and cat are part of every Git for Windows
    /// install. Inside double quotes only <c>\ " $ `</c> are special, so they are escaped; Windows separators become forward
    /// slashes, which the shell and Windows both accept.
    /// </summary>
    public static string SequenceEditor(string todoPath, bool windows)
    {
        var path = windows ? todoPath.Replace('\\', '/') : todoPath;
        var quoted = new System.Text.StringBuilder("cat \"");
        foreach (var c in path)
        {
            if (c is '\\' or '"' or '$' or '`') quoted.Append('\\');
            quoted.Append(c);
        }
        return quoted.Append("\" >").ToString();
    }
}
