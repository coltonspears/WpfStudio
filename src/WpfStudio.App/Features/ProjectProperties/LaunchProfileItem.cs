using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Tasks;
using WpfStudio.Contracts;
using WpfStudio.Core.ChoiceInputs;
using WpfStudio.Core.Projects;

namespace WpfStudio.App.Features.ProjectProperties;

/// <summary>
/// A launch profile on the Debug page. <see cref="OriginalName"/> is its name in launchSettings.json, null until a new
/// profile is saved; <see cref="CopyOf"/> names the profile a duplicate was made from, whose other settings it keeps.
/// </summary>
public sealed partial class LaunchProfileItem : ObservableObject
{
    public const string ProjectCommand = "Project", ExecutableCommand = "Executable";

    public LaunchProfileItem(LaunchProfileData profile, string? originalName, string? copyOf = null)
    {
        OriginalName = originalName;
        CopyOf = copyOf;
        Name = profile.Name;
        CommandName = profile.CommandName ?? "";
        ExecutablePath = profile.ExecutablePath ?? "";
        CommandLineArgs = profile.CommandLineArgs ?? "";
        WorkingDirectory = profile.WorkingDirectory ?? "";
        foreach (var (name, value) in profile.Environment)
        {
            AddVariable(name, value);
            _readKeys.Add(name);
        }
        EnvironmentVariables.CollectionChanged += VariablesChanged;
        // Profiles that IIS, a WSL distribution or another tool runs keep their command, which the list then offers too.
        if (CommandName.Length > 0 && !CommandNames.Contains(CommandName)) CommandNames.Add(CommandName);
    }

    /// <summary>Environment variable names as the file has them, kept exactly while unchanged.</summary>
    private readonly HashSet<string> _readKeys = new(StringComparer.Ordinal);

    public string? OriginalName { get; }
    public string? CopyOf { get; }
    public ObservableCollection<string> CommandNames { get; } = [ProjectCommand, ExecutableCommand];
    public ObservableCollection<EnvironmentVariableRow> EnvironmentVariables { get; } = [];

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExecutable))]
    public partial string CommandName { get; set; } = "";

    [ObservableProperty]
    public partial string ExecutablePath { get; set; } = "";

    [ObservableProperty]
    public partial string CommandLineArgs { get; set; } = "";

    [ObservableProperty]
    public partial string WorkingDirectory { get; set; } = "";

    /// <summary>The first profile, which dotnet run and the Run toolbar start unless told otherwise.</summary>
    [ObservableProperty]
    public partial bool IsDefault { get; set; }

    [ObservableProperty]
    public partial string Error { get; set; } = "";

    /// <summary>A warning beside the program's path: nothing is there yet, or it is a folder. It does not stop Apply, since the program may be built later.</summary>
    [ObservableProperty]
    public partial string ExecutableNote { get; private set; } = "";

    /// <summary>A warning beside the working folder: it does not exist, or it is a file.</summary>
    [ObservableProperty]
    public partial string WorkingDirectoryNote { get; private set; } = "";

    public bool IsExecutable => CommandName == ExecutableCommand;

    /// <summary>Raised on any edit, for the page to recount its changes.</summary>
    public event Action? Changed;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not (nameof(Error) or nameof(IsDefault) or nameof(IsExecutable) or nameof(ExecutableNote) or nameof(WorkingDirectoryNote))) Changed?.Invoke();
    }

    /// <summary>What the page asks the file to hold. A name left as the file has it stays exactly so, spaces included; typed names are trimmed.</summary>
    public LaunchProfileData ToData() => new(Name == OriginalName ? Name : Name.Trim(), Blank(CommandName), Blank(ExecutablePath), Blank(CommandLineArgs), Blank(WorkingDirectory),
        [.. EnvironmentVariables.Where(row => row.Name.Trim().Length > 0)
            .Select(row => new KeyValuePair<string, string>(_readKeys.Contains(row.Name) ? row.Name : row.Name.Trim(), row.Value))]);

    private readonly ChoiceInputLatest _programCheck = new(), _folderCheck = new();
    private string _baseDirectory = "";

    /// <summary>Starts marking the two paths, read from the project's folder as relative paths are; each edit marks them again.</summary>
    internal void CheckPaths(string baseDirectory)
    {
        _baseDirectory = baseDirectory;
        CheckProgram();
        CheckFolder();
    }

    partial void OnExecutablePathChanged(string value)
    {
        if (_baseDirectory.Length > 0) CheckProgram();
    }

    partial void OnWorkingDirectoryChanged(string value)
    {
        if (_baseDirectory.Length > 0) CheckFolder();
    }

    private void CheckProgram()
    {
        var (path, folder) = (ExecutablePath, _baseDirectory);
        _programCheck.RunAsync(token => ChoiceInputPaths.NoteAsync(path, folder, ChoiceInputPathKind.File, token), note => ExecutableNote = note ?? "").Forget();
    }

    private void CheckFolder()
    {
        var (path, folder) = (WorkingDirectory, _baseDirectory);
        _folderCheck.RunAsync(token => ChoiceInputPaths.NoteAsync(path, folder, ChoiceInputPathKind.Folder, token), note => WorkingDirectoryNote = note ?? "").Forget();
    }

    private static string? Blank(string value) => value.Length == 0 ? null : value;

    private void AddVariable(string name, string value)
    {
        var row = new EnvironmentVariableRow { Name = name, Value = value };
        row.PropertyChanged += VariableChanged;
        EnvironmentVariables.Add(row);
    }

    private void VariablesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Changed?.Invoke();

    private void VariableChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(EnvironmentVariableRow.FocusName)) Changed?.Invoke();
    }

    [RelayCommand]
    private void AddEnvironmentVariable()
    {
        AddVariable("", "");
        EnvironmentVariables[^1].FocusName = true;
    }

    [RelayCommand]
    private void RemoveEnvironmentVariable(EnvironmentVariableRow? row)
    {
        if (row == null) return;
        row.PropertyChanged -= VariableChanged;
        EnvironmentVariables.Remove(row);
    }
}
