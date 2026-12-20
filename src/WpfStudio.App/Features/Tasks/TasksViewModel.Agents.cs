using System.Runtime.CompilerServices;
using WpfStudio.Contracts;
using WpfStudio.Core.Tasks;
using WpfStudio.Mcp.Tools;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Features.Tasks;

/// <summary>
/// The Tasks pane as an agent uses it: the same tasks, runs that go through the same path as the pane's Run, in a terminal tab the
/// user sees, and the end of each run's output as plain text. Everything here is called on the UI thread.
/// </summary>
public sealed partial class TasksViewModel
{
    // The newest lines of each task's latest run. Kept beside the row rather than on it, and only as long as the row lives.
    private readonly ConditionalWeakTable<TaskItemViewModel, TaskOutputTail> _tails = new();

    /// <summary>Gives a run's output to a new tail for the task as well as to <paramref name="observe"/>; called on the UI thread as the run starts.</summary>
    private Action<byte[]> WithOutputTail(TaskItemViewModel item, Action<byte[]>? observe)
    {
        var tail = new TaskOutputTail();
        _tails.AddOrUpdate(item, tail);
        return observe is null ? bytes => tail.Write(bytes) : bytes =>
        {
            tail.Write(bytes);
            observe(bytes);
        };
    }

    /// <summary>
    /// Keeps the last line a run wrote without a line break: once its program has exited, or the terminal's reader has reached the end
    /// of its output, whichever comes first. Called on the UI thread once the run's terminal tab exists.
    /// </summary>
    private void FlushOutputTailAtEnd(TaskItemViewModel item, TerminalSessionViewModel tab)
    {
        if (!_tails.TryGetValue(item, out var tail)) return;
        FlushAsync().Forget();

        async Task FlushAsync()
        {
            await Task.WhenAny(tab.Session.Exited, tab.Session.Output.Completion).ConfigureAwait(false);
            tail.Flush();
        }
    }

    /// <summary>The tasks, read again from their files, with the state of each one's latest run.</summary>
    public async Task<StudioTaskCatalog> CatalogForAgentAsync()
    {
        await ReloadAsync();
        return new([.. _all.Select(InfoForAgent)], [.. FileProblems.Select(problem => problem.Location + ": " + problem.Message)], Status);
    }

    public async Task<StudioTaskRun> RunStateForAgentAsync(string label, int tail)
    {
        if (_all.Count == 0) await ReloadAsync();
        return RunForAgent(FindForAgent(label), tail);
    }

    /// <summary>
    /// Runs the task as the pane's Run does, dependencies first, and says in the status bar how it ended. With <paramref name="wait"/> it
    /// returns once the run ended, a background task once it started; cancelling stops the wait, not the task.
    /// </summary>
    public async Task<StudioTaskRun> RunForAgentAsync(string label, bool wait, int tail, CancellationToken token)
    {
        await ReloadAsync();
        var item = FindForAgent(label);
        if (item.IsRunning) throw new InvalidOperationException($"Task '{item.Label}' is already running. tasks_status reads its output; tasks_cancel stops it.");
        _host.ReportStatus($"Running task '{item.Label}'…");
        Task<bool> run;
        try
        {
            run = RunTaskAsync(item, []);
        }
        catch (TaskConfigurationException ex)
        {
            _host.ReportStatus(ex.Message);
            throw new InvalidOperationException(ex.Message, ex);
        }
        _host.GuardAsync(async () => _host.ReportStatus(EndStatus(item, await run))).Forget();
        if (wait)
        {
            try
            {
                await run.WaitAsync(token);
            }
            catch (TaskConfigurationException ex)
            {
                throw new InvalidOperationException(ex.Message, ex);
            }
        }
        return RunForAgent(item, tail);
    }

    /// <summary>Stops the task as the pane's Stop does. False when it was not running.</summary>
    public bool StopForAgent(string label)
    {
        var item = FindForAgent(label);
        if (!item.IsRunning) return false;
        Stop(item, []);
        return true;
    }

    private TaskItemViewModel FindForAgent(string label) =>
        Find(label) ?? _all.FirstOrDefault(item => item.Label.Equals(label, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"No task is labeled '{label}'. tasks_list lists them.");

    private static string EndStatus(TaskItemViewModel item, bool succeeded) => item.State switch
    {
        TaskRunState.Running => $"Task '{item.Label}' is running in the background",
        TaskRunState.Stopped => $"Task '{item.Label}' was stopped",
        _ when succeeded => $"Task '{item.Label}' succeeded",
        _ => $"Task '{item.Label}' failed" + (item.ExitCode is { } code ? $" with exit code {code}" : ""),
    };

    private StudioTaskRun RunForAgent(TaskItemViewModel item, int tail) =>
        _tails.TryGetValue(item, out var output) ? new(InfoForAgent(item), output.Last(tail), output.Total) : new(InfoForAgent(item), [], 0);

    private static StudioTaskInfo InfoForAgent(TaskItemViewModel item)
    {
        var task = item.Definition;
        string command = string.Join(' ', [task.Command, .. task.Args.Select(arg => arg.Contains(' ', StringComparison.Ordinal) ? $"\"{arg}\"" : arg)]).Trim();
        return new(task.Label, command, task.Detail,
            task.Group switch { TaskGroup.Build => "build", TaskGroup.Test => "test", _ => "" }, task.IsDefault,
            task.Source switch { TaskSource.Personal => "personal", TaskSource.Shared => "shared", _ => "vscode" },
            task.IsBackground, task.IsHidden, task.DependsOn,
            item.State switch
            {
                TaskRunState.Running => StudioTaskState.Running, TaskRunState.Succeeded => StudioTaskState.Succeeded, TaskRunState.Failed => StudioTaskState.Failed,
                TaskRunState.Stopped => StudioTaskState.Stopped, _ => StudioTaskState.Idle,
            },
            item.ExitCode, [.. item.Diagnostics], task.SourcePath.Length == 0 ? null : task.Line > 0 ? $"{task.SourcePath}:{task.Line}" : task.SourcePath);
    }
}
