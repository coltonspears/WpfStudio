using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.ChoiceInputs;
using WpfStudio.Core.Inputs;
using WpfStudio.Core.Tasks;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Features.Tasks;

public enum TaskRunState { Idle, Running, Succeeded, Failed, Stopped }

/// <summary>One task in the Tasks pane, with the state of its latest run. A reload keeps the row and swaps in the new definition.</summary>
public sealed partial class TaskItemViewModel(StudioTask task) : ObservableObject
{
    private readonly HashSet<WorkspaceDiagnostic> _known = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label), nameof(Detail), nameof(GroupText), nameof(SourceText), nameof(ToolTip), nameof(CanEdit))]
    public partial StudioTask Definition { get; set; } = task;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(StateText))]
    public partial TaskRunState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial int? ExitCode { get; set; }

    public string Label => Definition.Label;
    public bool IsRunning => State == TaskRunState.Running;
    public string GroupText => Definition.Group switch { TaskGroup.Build => Definition.IsDefault ? "build (default)" : "build", TaskGroup.Test => Definition.IsDefault ? "test (default)" : "test", _ => "" };
    public string SourceText => Definition.Source switch { TaskSource.Personal => "Personal", TaskSource.Shared => "Shared", _ => "VS Code" };
    public bool CanEdit => Definition.SourcePath.Length > 0;

    /// <summary>The task's own description, or else what it runs.</summary>
    public string Detail => Definition.Detail.Length > 0 ? Definition.Detail
        : Definition.HasCommand ? string.Join(' ', Definition.Args.Prepend(Definition.Command))
        : (Definition.DependsInSequence ? "Runs in order: " : "Runs together: ") + string.Join(", ", Definition.DependsOn);

    public string ToolTip => string.Join(Environment.NewLine, new[]
    {
        Definition.HasCommand ? (Definition.Kind == TaskKind.Process ? "Process: " : "Shell: ") + string.Join(' ', Definition.Args.Prepend(Definition.Command)) : "",
        Definition.DependsOn.Count > 0 ? (Definition.DependsInSequence ? "Depends on, in order: " : "Depends on: ") + string.Join(", ", Definition.DependsOn) : "",
        Definition.IsBackground ? "Keeps running in the background" : "",
        Definition.ProblemMatcher == TaskProblemMatcher.MSBuild ? "MSBuild errors and warnings go to Problems" : "",
        Definition.SourcePath.Length > 0 ? "Defined in " + Definition.SourcePath + (Definition.Line > 0 ? $" line {Definition.Line}" : "") : "",
    }.Concat(Definition.Notes).Where(line => line.Length > 0));

    public string StateText => State switch
    {
        TaskRunState.Running => "Running",
        TaskRunState.Succeeded => "Succeeded",
        TaskRunState.Failed => ExitCode is { } code ? $"Failed (exit {code})" : "Failed",
        TaskRunState.Stopped => "Stopped",
        _ => ""
    };

    /// <summary>The tab of the latest run, which a new run replaces once this one has finished.</summary>
    internal TerminalSessionViewModel? Terminal { get; set; }
    /// <summary>The latest run until its program ends; a background task's run ends when it has started.</summary>
    internal System.Threading.Tasks.Task<bool>? CurrentRun { get; set; }
    internal bool StopRequested { get; set; }
    /// <summary>Problems read from the latest run's output.</summary>
    internal List<WorkspaceDiagnostic> Diagnostics { get; } = [];

    internal bool AddDiagnostic(WorkspaceDiagnostic diagnostic)
    {
        if (Diagnostics.Count >= 2000 || !_known.Add(diagnostic)) return false;
        Diagnostics.Add(diagnostic);
        return true;
    }

    internal void ClearDiagnostics()
    {
        Diagnostics.Clear();
        _known.Clear();
    }
}

/// <summary>One environment variable of the New task form.</summary>
public sealed partial class EnvironmentVariableRow : ObservableObject
{
    public EnvironmentVariableRow() => ValueChoices = new(() => Value, value => Value = value);

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    /// <summary>The values a well-known variable takes (Development, Staging, Production; 0 and 1), which the value box offers; empty for any other name.</summary>
    public EditableChoices ValueChoices { get; }
    partial void OnNameChanged(string value) => ValueChoices.Replace(ChoiceInputEnvironment.ValuesFor(value));
    partial void OnValueChanged(string value) => ValueChoices.NotifyTextChanged();

    /// <summary>Asks the view to focus the name; the view clears it once done.</summary>
    [ObservableProperty]
    public partial bool FocusName { get; set; }
}

/// <summary>The New task form: what it holds becomes a task in the shared or the personal tasks file.</summary>
public sealed partial class TaskEditorViewModel : ObservableObject
{
    public IReadOnlyList<TaskGroup> Groups { get; } = [TaskGroup.None, TaskGroup.Build, TaskGroup.Test];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Label { get; set; } = "";

    /// <summary>Starts the command directly instead of through PowerShell.</summary>
    [ObservableProperty]
    public partial bool IsProcess { get; set; }

    [ObservableProperty]
    public partial string Command { get; set; } = "";

    [ObservableProperty]
    public partial string Arguments { get; set; } = "";

    [ObservableProperty]
    public partial string WorkingDirectory { get; set; } = "";

    /// <summary>
    /// What the working folder usually is: the folder variables, then each project's folder under <c>${workspaceFolder}</c>.
    /// Filled when the form opens and not while it is open, so a chosen item is never taken from under the dropdown; any other folder can be typed.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> WorkingDirectories { get; set; } = [];

    /// <summary>Common programs, then the commands this workspace's tasks run; filled when the form opens. Any command can be typed.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Commands { get; set; } = [];

    /// <summary>Well-known environment variable names, then the ones this workspace's tasks set; filled when the form opens.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> VariableNames { get; set; } = [];

    /// <summary>Variables set for the task only, one row each.</summary>
    public ObservableCollection<EnvironmentVariableRow> EnvironmentVariables { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroup))]
    public partial TaskGroup Group { get; set; }

    [ObservableProperty]
    public partial bool IsDefault { get; set; }

    [ObservableProperty]
    public partial bool MatchMSBuildProblems { get; set; }

    /// <summary>Saves to the personal file instead of the repository's .wpfstudio/tasks.json.</summary>
    [ObservableProperty]
    public partial bool SaveToPersonal { get; set; }

    [ObservableProperty]
    public partial string Error { get; set; } = "";

    [ObservableProperty]
    public partial string TestStatus { get; set; } = "";

    public bool HasGroup => Group != TaskGroup.None;
    internal TaskItemViewModel? TestRun { get; set; }

    [RelayCommand]
    private void AddVariable()
    {
        var row = new EnvironmentVariableRow { FocusName = true };
        EnvironmentVariables.Add(row);
    }

    [RelayCommand]
    private void RemoveVariable(EnvironmentVariableRow? row)
    {
        if (row != null) EnvironmentVariables.Remove(row);
    }

    public void Reset(bool personal)
    {
        Label = "";
        IsProcess = false;
        Command = "";
        Arguments = "";
        WorkingDirectory = "";
        EnvironmentVariables.Clear();
        Group = TaskGroup.None;
        IsDefault = false;
        MatchMSBuildProblems = false;
        SaveToPersonal = personal;
        Error = "";
        TestStatus = "";
    }

    /// <summary>The form as a task definition; throws <see cref="TaskConfigurationException"/> with what to fix.</summary>
    public TaskDraft ToDraft()
    {
        var label = Label.Trim();
        if (label.Length == 0) throw new TaskConfigurationException("Give the task a label.");
        var command = Command.Trim();
        if (command.Length == 0) throw new TaskConfigurationException("Enter the command to run.");
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var variable in EnvironmentVariables)
        {
            var name = variable.Name.Trim();
            if (name.Length == 0)
            {
                // An empty row, such as one added and not filled in, is left out.
                if (variable.Value.Length == 0) continue;
                throw new TaskConfigurationException($"Name the environment variable whose value is \"{variable.Value}\".");
            }
            if (name.Contains('=', StringComparison.Ordinal)) throw new TaskConfigurationException($"An environment variable name cannot contain '=': \"{name}\".");
            environment[name] = variable.Value;
        }
        var args = WpfStudio.Workspace.BuildService.SplitArguments(Arguments.Trim());
        return new TaskDraft(label, IsProcess ? TaskKind.Process : TaskKind.Shell, command, args, WorkingDirectory.Trim() is { Length: > 0 } directory ? directory : null,
            environment, Group, Group != TaskGroup.None && IsDefault, MatchMSBuildProblems);
    }

    /// <summary>The draft as a task that can run before it is saved.</summary>
    public static StudioTask ToTask(TaskDraft draft, string label) => new()
    {
        Label = label,
        Kind = draft.Kind,
        Command = draft.Command,
        Args = draft.Args,
        WorkingDirectory = draft.WorkingDirectory,
        Environment = draft.Environment,
        Group = draft.Group,
        IsDefault = draft.IsDefault,
        ProblemMatcher = draft.MatchMSBuildProblems ? TaskProblemMatcher.MSBuild : TaskProblemMatcher.None,
        Source = TaskSource.Personal
    };
}
