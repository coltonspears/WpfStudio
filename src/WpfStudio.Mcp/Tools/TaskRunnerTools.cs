using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;

namespace WpfStudio.Mcp.Tools;

public enum StudioTaskState { Idle, Running, Succeeded, Failed, Stopped }

/// <summary>A task of the IDE's Tasks pane and the state of its latest run.</summary>
/// <param name="Command">What it runs, as written in its tasks file; empty for a task that only runs its dependencies.</param>
/// <param name="Group">build, test or empty.</param>
/// <param name="Source">Where it is defined: shared (.wpfstudio/tasks.json), vscode (.vscode/tasks.json) or personal (the user's profile).</param>
/// <param name="Background">It keeps running, such as a watcher or a server; a run counts as done once it has started.</param>
/// <param name="Hidden">It only runs as another task's dependency.</param>
/// <param name="Problems">Compiler errors and warnings the latest run's output held, read by the MSBuild problem matcher.</param>
public sealed record StudioTaskInfo(string Label, string Command, string Detail, string Group, bool IsDefault, string Source, bool Background, bool Hidden,
    IReadOnlyList<string> DependsOn, StudioTaskState State, int? ExitCode, IReadOnlyList<WorkspaceDiagnostic> Problems, string? DefinedIn = null);

/// <param name="Output">The last lines the latest run wrote to its terminal, as plain text.</param>
/// <param name="OutputLines">Every line the latest run wrote so far, of which <paramref name="Output"/> is the end.</param>
public sealed record StudioTaskRun(StudioTaskInfo Task, IReadOnlyList<string> Output, int OutputLines);

/// <param name="FileProblems">What is wrong in the tasks files, one sentence each.</param>
public sealed record StudioTaskCatalog(IReadOnlyList<StudioTaskInfo> Tasks, IReadOnlyList<string> FileProblems, string Status);

/// <summary>The IDE's task runner: tasks from .vscode/tasks.json, .wpfstudio/tasks.json and the user's profile. Every member may be called from any thread.</summary>
public interface ITaskRunnerHost
{
    /// <summary>The tasks, read again from their files.</summary>
    Task<StudioTaskCatalog> GetTasksAsync(CancellationToken cancellationToken);
    /// <summary>The task with this label and its latest run, with at most <paramref name="tail"/> lines of output.</summary>
    /// <exception cref="InvalidOperationException">No task has that label.</exception>
    Task<StudioTaskRun> GetTaskAsync(string label, int tail, CancellationToken cancellationToken);
    /// <summary>
    /// Runs the task in its own terminal tab, its dependencies first, as the Tasks pane's Run does. With <paramref name="wait"/> it returns once the
    /// run ended (a background task: once it started); otherwise once it started. Cancelling stops the wait, not the task.
    /// </summary>
    /// <exception cref="InvalidOperationException">No task has that label, it is already running, or it cannot start; the message says which.</exception>
    Task<StudioTaskRun> RunAsync(string label, bool wait, int tail, CancellationToken cancellationToken);
    /// <summary>Stops the task's program and the dependencies it waits for. False when it was not running.</summary>
    Task<bool> StopAsync(string label, CancellationToken cancellationToken);
}

/// <param name="Problems">How many errors and warnings the latest run's output held.</param>
public sealed record TaskRow(string Label, string State, string? Group = null, string? Detail = null, string? Source = null, bool? Background = null, IReadOnlyList<string>? DependsOn = null, int? ExitCode = null, int? Problems = null);

public sealed record TaskList(int Total, IReadOnlyList<TaskRow> Tasks, IReadOnlyList<string>? FileProblems = null, string? Note = null);

/// <param name="Output">The end of what the run wrote, as plain text, oldest line first.</param>
/// <param name="Problems">Errors first; problems_list has them too, with origin build.</param>
public sealed record TaskStatus(string Label, string State, string Command, bool Background, IReadOnlyList<string> Output, int OutputLines, IReadOnlyList<ProblemRow> Problems, bool ProblemsTruncated, int? ExitCode = null, string? Note = null);

/// <summary>Listing, running and stopping the tasks of the IDE's Tasks pane.</summary>
public sealed class TaskRunnerToolProvider(ITaskRunnerHost host) : IMcpToolProvider
{
    public string Id => "tasks";
    public string Title => "Tasks";
    public string Summary => "List the tasks of .vscode/tasks.json, .wpfstudio/tasks.json and the user's profile, run one in the IDE's terminal, read its output and stop it.";

    public string Instructions =>
        """
        tasks_list shows the tasks the IDE knows, with the state of each one's latest run. tasks_run runs one by its label in its own terminal tab, where the user sees it, and by default waits for it to end and returns its exit code, the end of its output and the compiler problems it printed. A background task (a watcher or a server) is done once it started; tasks_status reads its output later and tasks_cancel stops it.
        tasks_run is offered only when the user allowed agents to start programs under Settings > Agents: a task runs whatever command its file names.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new TaskRunnerTools(host, options));
}

internal sealed class TaskRunnerTools(ITaskRunnerHost host, StudioMcpOptions options)
{
    [McpServerTool(Name = "tasks_list", Title = "List the tasks", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the tasks of the IDE's Tasks pane: those of .vscode/tasks.json and .wpfstudio/tasks.json in the repository and the user's own, each with its label, what it runs, its group (build or test), where it is defined, the tasks it depends on and how its latest run went (idle, running, succeeded, failed, stopped). Hidden tasks, which only run as dependencies, are left out unless asked for. Problems in the tasks files are listed too.")]
    public async Task<TaskList> List(
        [Description("Only tasks whose label or command contains this text.")] string? text = null,
        [Description("Also list hidden tasks.")] bool includeHidden = false,
        CancellationToken cancellationToken = default)
    {
        var catalog = await host.GetTasksAsync(cancellationToken).ConfigureAwait(false);
        var tasks = catalog.Tasks.Where(t => (includeHidden || !t.Hidden)
            && (string.IsNullOrWhiteSpace(text) || t.Label.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase) || t.Command.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))).ToArray();
        var rows = tasks.Take(300).Select(t => new TaskRow(t.Label, State(t.State), Empty(t.Group + (t.IsDefault ? " (default)" : "")), Empty(ToolInput.Clip(t.Detail, 300)), t.Source,
            t.Background ? true : null, t.DependsOn.Count == 0 ? null : t.DependsOn, t.ExitCode, t.Problems.Count == 0 ? null : t.Problems.Count)).ToArray();
        string? note = catalog.Tasks.Count == 0 ? catalog.Status
            : tasks.Length == 0 ? "No task matches."
            : tasks.Length > rows.Length ? $"{tasks.Length - rows.Length} more are not shown; filter with text." : null;
        return new(tasks.Length, rows, catalog.FileProblems.Count == 0 ? null : [.. catalog.FileProblems.Take(20).Select(p => ToolInput.Clip(p, 500)!)], note);
    }

    [McpServerTool(Name = "tasks_run", Title = "Run a task", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Launch)]
    [Description("Runs a task of the Tasks pane by its label, as the pane's Run does: the tasks it depends on first, then its command in its own terminal tab, where the user sees it. By default it waits for the end and returns the exit code, the last lines of output and the compiler problems the output held; a background task (a watcher or a server) is done once it has started. With wait false it returns once the task started. A task that is already running is refused: tasks_status reads it, tasks_cancel stops it. Cancelling the call stops the waiting, not the task.")]
    public async Task<TaskStatus> Run(
        [Description("The task's label, as tasks_list prints it.")] string label,
        [Description("Wait for the task to end. With false the call returns once it started, and tasks_status says how it is going.")] bool wait = true,
        [Description("At most this many of the last output lines, 0 to 500.")] int tail = 60,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string name = Label(label);
        var run = await ToolInput.WithProgressAsync(_ => host.RunAsync(name, wait, Math.Clamp(tail, 0, 500), cancellationToken), progress, "Task " + name, cancellationToken).ConfigureAwait(false);
        return Status(run, wait);
    }

    [McpServerTool(Name = "tasks_status", Title = "How a task's run is going", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reads a task's latest run, whoever started it: its state (idle, running, succeeded, failed, stopped), exit code, the last lines it wrote to its terminal as plain text, and the compiler problems its output held. Use it to follow a background task or one started with wait false.")]
    public async Task<TaskStatus> Status(
        [Description("The task's label, as tasks_list prints it.")] string label,
        [Description("At most this many of the last output lines, 0 to 500.")] int tail = 60,
        CancellationToken cancellationToken = default) =>
        Status(await host.GetTaskAsync(Label(label), Math.Clamp(tail, 0, 500), cancellationToken).ConfigureAwait(false), wait: true);

    [McpServerTool(Name = "tasks_cancel", Title = "Stop a task", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Stops a running task of the Tasks pane, whoever started it, as the pane's Stop does: its program ends, and so do the tasks it is waiting for. Its terminal tab stays with what it wrote.")]
    public async Task<Done> Cancel(
        [Description("The task's label, as tasks_list prints it.")] string label,
        CancellationToken cancellationToken = default)
    {
        string name = Label(label);
        return new(await host.StopAsync(name, cancellationToken).ConfigureAwait(false) ? $"Task '{name}' is being stopped." : $"Task '{name}' was not running.");
    }

    private TaskStatus Status(StudioTaskRun run, bool wait)
    {
        var task = run.Task;
        var problems = ToolInput.MostSevereFirst(task.Problems, d => d).Take(50).Select(d => ToolInput.Row(d, ProblemOrigin.Build)).ToArray();
        string? note = task.State switch
        {
            StudioTaskState.Running when task.Background => "The task runs in the background. tasks_status reads its output later; tasks_cancel stops it.",
            StudioTaskState.Running when !wait => "The task is running. tasks_status says how it is going; tasks_cancel stops it.",
            StudioTaskState.Running => "The task is still running. tasks_status says how it is going; tasks_cancel stops it.",
            StudioTaskState.Failed when task.Problems.Count > 0 => "The task failed. problems lists what its output reported.",
            StudioTaskState.Failed => "The task failed. output has the end of what it wrote.",
            StudioTaskState.Idle => options.Allows(McpAccess.Launch) ? "The task has not run in this session. tasks_run runs it." : "The task has not run in this session.",
            _ => null,
        };
        return new(task.Label, State(task.State), ToolInput.Clip(task.Command, 1000) ?? "", task.Background,
            [.. run.Output.Select(line => ToolInput.Clip(line, 2000)!)], run.OutputLines, problems, task.Problems.Count > problems.Length, task.ExitCode, note);
    }

    private static string Label(string? label) => (label ?? "").Trim() is { Length: > 0 } name ? name : throw new McpException("Give the task's label; tasks_list lists them.");
    private static string State(StudioTaskState state) => state.ToString().ToLowerInvariant();
    private static string? Empty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
