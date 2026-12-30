using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Agents;

/// <summary>One row of the Problems pane as an agent is told about it.</summary>
public sealed record AgentProblem(string Severity, string Code, string Message, string Path, int Line);

/// <summary>One entry of the Agents pane's prompt menu. <c>{file}</c> in <see cref="Text"/> stands for the file in the editor.</summary>
public sealed record AgentQuickPrompt(string Label, string Text)
{
    public bool NeedsFile => Text.Contains(AgentPrompts.FilePlaceholder, StringComparison.Ordinal);
}

/// <summary>
/// The text WpfStudio types into an agent's prompt. It is typed, not sent: the user reads it, adds to it and presses
/// Enter. Nothing here reads a file; an agent gets a path and opens the file itself.
/// </summary>
public static class AgentPrompts
{
    public const string FilePlaceholder = "{file}";

    /// <summary>The prompt menu of the Agents pane. This list is all there is to it: add a line to add a prompt.</summary>
    public static IReadOnlyList<AgentQuickPrompt> Quick { get; } =
    [
        new("Fix the build errors", "Build the solution and fix the build errors. Build again until it succeeds."),
        new("Review my uncommitted changes", "Review my uncommitted changes. Point out bugs and risky edits, and do not change any file yet."),
        new("Write tests for the current file", "Write tests for " + FilePlaceholder + ". Follow the conventions of the tests this solution already has."),
        new("Explain the current file", "Explain what " + FilePlaceholder + " does and how the rest of the solution uses it.")
    ];

    /// <summary>More problems than this are counted rather than listed; an agent connected to WpfStudio's tools can ask for the rest.</summary>
    public const int MaximumProblems = 20;
    /// <summary>The lines of a failing test's stack trace that are handed over. The top of a trace names the failing code; the rest is the test runner.</summary>
    public const int MaximumStackLines = 8;
    private const int MaximumMessageLength = 2000;

    /// <summary>
    /// A path as an agent's prompt names it: relative to the workspace folder with forward slashes when it lies inside,
    /// otherwise in full. Lines are given when <paramref name="startLine"/> is positive.
    /// </summary>
    public static string FileReference(AgentFileNotation notation, string? workspaceFolder, string path, int startLine = 0, int endLine = 0)
    {
        var relative = RelativePath(workspaceFolder, path);
        var inside = !Path.IsPathRooted(relative);
        var hasLines = startLine > 0;
        if (endLine < startLine) endLine = startLine;
        var lines = !hasLines ? "" : startLine == endLine ? string.Create(CultureInfo.InvariantCulture, $"line {startLine}") : string.Create(CultureInfo.InvariantCulture, $"lines {startLine}-{endLine}");
        // Agents disagree on how an @ reference escapes a space, and a full Windows path after @ is read as a relative one by some. Both are named in plain words.
        if (notation == AgentFileNotation.Plain || !inside || relative.Any(char.IsWhiteSpace))
        {
            var name = relative.Any(char.IsWhiteSpace) ? "\"" + relative + "\"" : relative;
            return hasLines ? name + " (" + lines + ")" : name;
        }
        if (!hasLines) return "@" + relative;
        return notation == AgentFileNotation.AtWithLines
            ? string.Create(CultureInfo.InvariantCulture, $"@{relative}#{startLine}-{endLine}")
            : "@" + relative + " (" + lines + ")";
    }

    /// <summary>
    /// The lines, counted from 1, that a selection of <paramref name="length"/> characters at <paramref name="start"/> covers.
    /// A selection that ends where a line begins does not take that line, as an editor shows it.
    /// </summary>
    public static (int Start, int End) Lines(string text, int start, int length)
    {
        start = Math.Clamp(start, 0, text.Length);
        var end = Math.Clamp(start + Math.Max(0, length), start, text.Length);
        var first = 1 + text.AsSpan(0, start).Count('\n');
        var last = first + text.AsSpan(start, end - start).Count('\n');
        if (last > first && text[end - 1] == '\n') last--;
        return (first, last);
    }

    /// <summary><paramref name="path"/> below <paramref name="workspaceFolder"/> with forward slashes, or the full path when it is elsewhere.</summary>
    public static string RelativePath(string? workspaceFolder, string path)
    {
        if (string.IsNullOrWhiteSpace(workspaceFolder)) return path;
        var relative = Path.GetRelativePath(workspaceFolder, path);
        return relative == "." || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? path
            : relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>Asks for a fix of the selected problems. One problem stays on one line, which reads better in a prompt box.</summary>
    public static string Problems(IReadOnlyList<AgentProblem> problems, string? workspaceFolder)
    {
        if (problems.Count == 0) return "";
        if (problems.Count == 1) return "Fix this " + Kind(problems[0]) + ": " + Describe(problems[0], workspaceFolder);
        var text = new StringBuilder("Fix these problems:");
        foreach (var problem in problems.Take(MaximumProblems)) text.Append("\n- ").Append(Kind(problem)).Append(' ').Append(Describe(problem, workspaceFolder));
        if (problems.Count > MaximumProblems)
            text.Append(CultureInfo.InvariantCulture, $"\n- and {problems.Count - MaximumProblems} more in the Problems pane");
        return text.ToString();
    }

    /// <summary>Asks about a failed test, with the top of its stack trace.</summary>
    public static string TestFailure(string testName, string? message, string? stackTrace)
    {
        var text = new StringBuilder("This test fails: ").Append(OneLine(testName));
        if (Clip(message) is { Length: > 0 } reason) text.Append("\nMessage: ").Append(reason.ReplaceLineEndings("\n"));
        var frames = (stackTrace ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(MaximumStackLines).ToArray();
        if (frames.Length > 0) text.Append("\nStack trace:\n").AppendJoin('\n', frames);
        return text.Append("\nFind out why it fails and fix the cause.").ToString();
    }

    /// <summary>Asks for sample values that suit a view. <paramref name="view"/> is the reference from <see cref="FileReference"/>.</summary>
    public static string SampleData(string view) =>
        "Write realistic sample data for the designer preview of " + view + ". Call WpfStudio's xaml_sample_values tool without values to see which members the view shows and their types, " +
        "read the view and its view model to learn what they mean, then call the tool again with values for them: short, varied, consistent across the properties of one item, and nothing real or personal. " +
        "Look at the view with xaml_preview_render afterwards, also with the states empty, longText and error, and tell me what looks wrong.";

    /// <summary>Asks for a narrated video and a page about a view, or about a control of its project. <paramref name="view"/> is the reference from <see cref="FileReference"/>.</summary>
    public static string Usage(string view, string? controlType) =>
        "Document how " + (controlType is null ? view : "the control " + controlType + " is used (its project is the one of " + view + ")") + (controlType is null ? " is used" : "") + ", with a narrated video. " +
        "Call WpfStudio's xaml_usage_describe tool to see the control, what can be used in it, its properties and the script it has so far, and read its source to learn what it is for. " +
        "Then write the script and make the video with xaml_usage_video: a short summary, 4 to 10 steps that do one thing each in the order a user would, and for each what is said, in one or two plain sentences a listener follows without seeing the code. " +
        "Look at the pictures it returns, correct steps that failed or do not show what is said, and make it again until it is right. Tell me where the page is.";

    /// <summary>
    /// Asks an agent to go on from a conversation that was held elsewhere and is now in the file at <paramref name="path"/>.
    /// </summary>
    public static string Continue(string path, string agentName, string title) =>
        $"Read \"{path}\". It is my conversation with {agentName} about \"{OneLine(title)}\". Check what has been done since, then go on from where it ended.";

    /// <summary>
    /// Asks an agent to go on from a conversation that somebody saved in the file at <paramref name="path"/>.
    /// </summary>
    public static string ContinueFile(string path) => $"Read \"{path}\". It is an earlier conversation with a coding agent. Check what has been done since, then go on from where it ended.";

    /// <summary>A prompt of the menu with its file filled in. <paramref name="file"/> is the reference from <see cref="FileReference"/>.</summary>
    public static string Fill(AgentQuickPrompt prompt, string file) => prompt.Text.Replace(FilePlaceholder, file, StringComparison.Ordinal);

    private static string Kind(AgentProblem problem) => problem.Severity.Trim().ToLowerInvariant() switch { "error" => "error", "warning" => "warning", _ => "problem" };

    private static string Describe(AgentProblem problem, string? workspaceFolder)
    {
        var text = new StringBuilder();
        if (problem.Code.Trim() is { Length: > 0 } code) text.Append(code).Append(": ");
        text.Append(OneLine(Clip(problem.Message)));
        if (problem.Path.Trim() is { Length: > 0 } path)
        {
            text.Append(" (").Append(RelativePath(workspaceFolder, path));
            if (problem.Line > 0) text.Append(CultureInfo.InvariantCulture, $" line {problem.Line}");
            text.Append(')');
        }
        return text.ToString();
    }

    private static string Clip(string? value)
    {
        var text = (value ?? "").Trim();
        return text.Length <= MaximumMessageLength ? text : text[..MaximumMessageLength] + "…";
    }

    private static string OneLine(string value) => string.Join(' ', value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
