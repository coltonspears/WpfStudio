using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Api;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.App.Features.Testing;

/// <summary>What the run setup form needs from the Tests pane.</summary>
public interface ITestRunSetupHost
{
    string? WorkspacePath { get; }
    /// <summary>The build configurations the solution has.</summary>
    IReadOnlyList<string> Configurations { get; }
    /// <summary>The configuration the build toolbar has chosen.</summary>
    string ToolbarConfiguration { get; }
    /// <summary>The test projects in the Tests pane.</summary>
    IReadOnlyList<string> TestProjectPaths { get; }
    /// <summary>How each test project runs, its frameworks and its own settings file. Asks MSBuild, so it takes a moment.</summary>
    Task<IReadOnlyList<TestRunSetupProject>> InspectTestProjectsAsync(CancellationToken cancel);
    Task<string?> PickRunSettingsAsync(string? folder);
    /// <summary>The setup changed; every run from now on uses it.</summary>
    void RunSetupChanged(TestRunSetup setup);
    void Close();
}

public enum TestRunSetupChoiceKind { Default, File, Browse }

/// <summary>An entry of the settings file dropdown: the project's own (or none), a file found under the solution, or Browse.</summary>
public sealed partial class TestRunSetupChoice(TestRunSetupChoiceKind kind, string label, string? path = null) : ObservableObject
{
    public TestRunSetupChoiceKind Kind { get; } = kind;
    public string? Path { get; } = path;

    [ObservableProperty]
    public partial string Label { get; set; } = label;

    public string ToolTip => Path ?? Label;
}

/// <summary>One environment variable of the form. <see cref="Error"/> says what is wrong with its name; such a row is not used.</summary>
public sealed partial class TestRunSetupVariableRow(TestRunSetupViewModel owner, string name, string value) : ObservableObject
{
    [ObservableProperty]
    public partial string Name { get; set; } = name;

    [ObservableProperty]
    public partial string Value { get; set; } = value;

    [ObservableProperty]
    public partial string? Error { get; internal set; }

    /// <summary>The value was saved for another Windows account, or cannot be read back, and has to be typed again.</summary>
    [ObservableProperty]
    public partial bool IsUnreadable { get; internal set; }

    partial void OnNameChanged(string value) => owner.VariablesChanged();

    partial void OnValueChanged(string value)
    {
        IsUnreadable = false;
        owner.VariablesChanged();
    }
}

/// <summary>
/// The run setup form of the Tests pane. Every change applies at once to the runs that start after it and is saved for the workspace;
/// a variable whose name is wrong is left out until it is right.
/// </summary>
public sealed partial class TestRunSetupViewModel : ObservableObject
{
    private readonly ITestRunSetupHost _host;
    private readonly TestRunSetupChoice _default = new(TestRunSetupChoiceKind.Default, "None");
    private readonly TestRunSetupChoice _browse = new(TestRunSetupChoiceKind.Browse, "Browse…");
    private CancellationTokenSource? _finding;
    private CancellationTokenSource? _inspecting;
    private TestRunSetupChoice? _previous;
    private bool _loading;
    private bool _hasFoundFiles;

    public TestRunSetupViewModel(ITestRunSetupHost host)
    {
        _host = host;
        SettingsChoices = [_default, _browse];
        SelectedSettings = _default;
        ConfigurationChoices = [ToolbarConfiguration];
        FrameworkChoices = [AllFrameworks];
        CommandPreview = Preview();
    }

    private static readonly Choice<string> ToolbarConfiguration = new("", "As the build toolbar", "The configuration chosen in the build toolbar");
    private static readonly Choice<string> AllFrameworks = new("", "All", "Every framework each test project targets");

    /// <summary>What runs use now.</summary>
    public TestRunSetup Applied { get; private set; } = TestRunSetup.None;

    public ObservableCollection<TestRunSetupChoice> SettingsChoices { get; }

    [ObservableProperty]
    public partial TestRunSetupChoice? SelectedSettings { get; set; }

    [ObservableProperty]
    public partial bool IsFindingSettings { get; private set; }

    public ObservableCollection<TestRunSetupVariableRow> Variables { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<Choice<string>> ConfigurationChoices { get; private set; }

    [ObservableProperty]
    public partial string SelectedConfiguration { get; set; } = "";

    public ObservableCollection<Choice<string>> FrameworkChoices { get; }

    [ObservableProperty]
    public partial string SelectedFramework { get; set; } = "";

    [ObservableProperty]
    public partial string ExtraArguments { get; set; } = "";

    /// <summary>The command a run starts with this setup, without the variables' values.</summary>
    [ObservableProperty]
    public partial string CommandPreview { get; private set; }

    /// <summary>Which variables had to be typed again, or empty.</summary>
    [ObservableProperty]
    public partial string UnreadableNote { get; private set; } = "";

    /// <summary>The test projects that run on Microsoft.Testing.Platform or cannot run here, or empty.</summary>
    [ObservableProperty]
    public partial string PlatformNote { get; private set; } = "";

    public static string StorageNote => "Saved for this solution in your WpfStudio profile, never in the repository. Values are protected for your Windows account, "
        + "set on the test process only, and never shown in Output.";

    partial void OnSelectedSettingsChanged(TestRunSetupChoice? oldValue, TestRunSetupChoice? newValue)
    {
        if (newValue?.Kind == TestRunSetupChoiceKind.Browse)
        {
            _previous = oldValue;
            BrowseAsync().Forget();
            return;
        }
        Apply();
    }

    partial void OnSelectedConfigurationChanged(string value) => Apply();
    partial void OnSelectedFrameworkChanged(string value) => Apply();
    partial void OnExtraArgumentsChanged(string value) => Apply();

    /// <summary>Shows the setup the workspace has. <paramref name="unreadable"/> names the variables whose values have to be typed again.</summary>
    public void Load(TestRunSetup setup, IReadOnlyList<string> unreadable)
    {
        _loading = true;
        try
        {
            SelectedSettings = setup.SettingsFile is { } file ? FileChoice(file) : _default;
            Variables.Clear();
            foreach (var variable in setup.Variables) Variables.Add(new(this, variable.Name, variable.Value) { IsUnreadable = unreadable.Contains(variable.Name, StringComparer.OrdinalIgnoreCase) });
            if (setup.Configuration is { } configuration && !ConfigurationChoices.Any(choice => choice.Value == configuration)) ConfigurationChoices = [.. ConfigurationChoices, new(configuration, configuration)];
            SelectedConfiguration = setup.Configuration ?? "";
            if (setup.Framework is { } framework && !FrameworkChoices.Any(choice => choice.Value == framework)) FrameworkChoices.Add(new(framework, framework));
            SelectedFramework = setup.Framework ?? "";
            ExtraArguments = setup.ExtraArguments ?? "";
            UnreadableNote = unreadable.Count == 0 ? "" : $"The value of {string.Join(", ", unreadable)} was saved for another Windows account or could not be read. Type it again.";
        }
        finally
        {
            _loading = false;
        }
        Apply();
    }

    /// <summary>The form was opened: the configurations and frameworks are read anew, the frameworks from the test projects off the UI thread.</summary>
    public async Task OpenedAsync()
    {
        var configurations = _host.Configurations.Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Select(name => new Choice<string>(name, name)).ToList();
        if (SelectedConfiguration.Length > 0 && !configurations.Any(choice => choice.Value == SelectedConfiguration)) configurations.Add(new(SelectedConfiguration, SelectedConfiguration));
        _loading = true;
        try
        {
            ConfigurationChoices = [ToolbarConfiguration, .. configurations];
        }
        finally
        {
            _loading = false;
        }
        OnPropertyChanged(nameof(SelectedConfiguration));

        _inspecting?.Cancel();
        using var inspecting = _inspecting = new CancellationTokenSource();
        IReadOnlyList<TestRunSetupProject> projects;
        try
        {
            projects = await _host.InspectTestProjectsAsync(inspecting.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_inspecting, inspecting)) _inspecting = null;
        }
        if (inspecting.IsCancellationRequested) return;
        ShowProjects(projects);
    }

    /// <summary>Takes in what the test projects say: their frameworks, their own settings files and which of them run on the testing platform.</summary>
    internal void ShowProjects(IReadOnlyList<TestRunSetupProject> projects)
    {
        _loading = true;
        try
        {
            foreach (var framework in projects.SelectMany(project => project.Frameworks).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
                if (!FrameworkChoices.Any(choice => string.Equals(choice.Value, framework, StringComparison.OrdinalIgnoreCase))) FrameworkChoices.Add(new(framework, framework));
        }
        finally
        {
            _loading = false;
        }
        OnPropertyChanged(nameof(SelectedFramework));
        var own = projects.Select(project => project.RunSettingsFile).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _default.Label = own.Length switch { 0 => "None", 1 => "From the project (" + Path.GetFileName(own[0]) + ")", _ => "From each project" };
        var special = projects.Where(project => project.Runner != TestRunSetupRunner.VSTest).Select(project => $"{Path.GetFileNameWithoutExtension(project.Path)}: {project.Note}").ToArray();
        PlatformNote = special.Length == 0 ? "" : string.Join(Environment.NewLine, special.Select(line => line + ".")) + Environment.NewLine
            + "Microsoft.Testing.Platform projects run as their own application, with the same settings file, filter, variables and arguments.";
        CommandPreview = Preview();
    }

    /// <summary>The dropdown opened: the settings files under the solution are looked for once, off the UI thread.</summary>
    public async Task FindSettingsFilesAsync()
    {
        if (_hasFoundFiles || IsFindingSettings || _host.WorkspacePath is not { } workspace || Path.GetDirectoryName(workspace) is not { } root) return;
        _finding?.Cancel();
        using var finding = _finding = new CancellationTokenSource();
        IsFindingSettings = true;
        IReadOnlyList<string> files;
        try
        {
            files = await Task.Run(() => TestRunSetupFiles.FindRunSettings(root, finding.Token), finding.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            IsFindingSettings = false;
            if (ReferenceEquals(_finding, finding)) _finding = null;
        }
        if (_host.WorkspacePath != workspace) return;
        _hasFoundFiles = true;
        foreach (var file in files) FileChoice(file);
    }

    /// <summary>Forgets what was found for the last workspace.</summary>
    public void Reset()
    {
        _finding?.Cancel();
        _inspecting?.Cancel();
        _hasFoundFiles = false;
        _loading = true;
        try
        {
            foreach (var choice in SettingsChoices.Where(choice => choice.Kind == TestRunSetupChoiceKind.File).ToArray()) SettingsChoices.Remove(choice);
            _default.Label = "None";
            while (FrameworkChoices.Count > 1) FrameworkChoices.RemoveAt(FrameworkChoices.Count - 1);
            PlatformNote = "";
        }
        finally
        {
            _loading = false;
        }
        Load(TestRunSetup.None, []);
    }

    private TestRunSetupChoice FileChoice(string path)
    {
        var known = SettingsChoices.FirstOrDefault(choice => choice.Kind == TestRunSetupChoiceKind.File && string.Equals(choice.Path, path, StringComparison.OrdinalIgnoreCase));
        if (known is not null) return known;
        var root = _host.WorkspacePath is { } workspace ? Path.GetDirectoryName(workspace) : null;
        var label = root is not null && path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? Path.GetRelativePath(root, path) : path;
        var choice = new TestRunSetupChoice(TestRunSetupChoiceKind.File, label, path);
        // Before Browse, which stays last.
        SettingsChoices.Insert(SettingsChoices.Count - 1, choice);
        return choice;
    }

    private async Task BrowseAsync()
    {
        // The dropdown finishes its own selection first.
        await Task.Yield();
        var folder = _host.WorkspacePath is { } workspace ? Path.GetDirectoryName(workspace) : null;
        var path = await _host.PickRunSettingsAsync(folder);
        SelectedSettings = path is null ? _previous ?? _default : FileChoice(Path.GetFullPath(path));
    }

    [RelayCommand]
    private void AddVariable() => Variables.Add(new(this, "", ""));

    [RelayCommand]
    private void RemoveVariable(TestRunSetupVariableRow? row)
    {
        if (row is null || !Variables.Remove(row)) return;
        VariablesChanged();
    }

    /// <summary>Back to running tests as the projects and the build toolbar say.</summary>
    [RelayCommand]
    private void Clear()
    {
        Load(TestRunSetup.None, []);
    }

    [RelayCommand]
    private void Close() => _host.Close();

    internal void VariablesChanged()
    {
        if (!_loading) Apply();
    }

    private void Apply()
    {
        if (_loading) return;
        var names = new List<string>();
        foreach (var row in Variables)
        {
            row.Error = TestRunSetup.CheckName(row.Name, names);
            names.Add(row.Name);
        }
        var variables = Variables.Where(row => row.Error is null).Select(row => new TestRunSetupVariable(row.Name, row.Value)).ToArray();
        Applied = new(SelectedSettings is { Kind: TestRunSetupChoiceKind.File, Path: { } file } ? file : null, variables.Length == 0 ? null : variables,
            Blank(SelectedConfiguration), Blank(SelectedFramework), Blank(ExtraArguments));
        CommandPreview = Preview();
        _host.RunSetupChanged(Applied);
    }

    private string Preview()
    {
        var project = _host.TestProjectPaths.FirstOrDefault() is { } path ? Path.GetFileName(path) : "Tests.csproj";
        var command = TestRunSetupCommand.Preview(Applied, Applied.Configuration ?? _host.ToolbarConfiguration, project);
        return Applied.Variables.Count == 0 ? command
            : command + Environment.NewLine + "Environment: " + string.Join(", ", Applied.Variables.Select(variable => variable.Name)) + " (values not shown)";
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
