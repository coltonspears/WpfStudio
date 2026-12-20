using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.TypeFiles;

/// <summary>One entry of the Scope list: which files the sync looks at, and why it cannot be chosen when it cannot.</summary>
public sealed record TypeFileScopeOption(TypeFileScope Scope, string Label, string? Unavailable = null)
{
    public bool IsAvailable => Unavailable is null;
    public override string ToString() => Label;
}

/// <summary>
/// The "Sync namespaces with folders" form: the scope, the rule the namespaces follow, and whether XAML follows too. Preview
/// completes with the request; the change review then shows every file before anything is written.
/// </summary>
public sealed partial class TypeFileSyncViewModel : ObservableObject
{
    public const string Rule = "Root namespace of the project + folder path";
    /// <summary>The rule, for the form's read-only line.</summary>
    public string RuleText => Rule;

    private TaskCompletionSource<TypeFileSyncRequest?>? _completion;
    private string? _path;
    private string? _projectPath;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>Raised when the form opens or closes, so the designer's native preview can step aside.</summary>
    public event Action? OpenChanged;
    partial void OnIsOpenChanged(bool value) => OpenChanged?.Invoke();

    /// <summary>Where the command was asked from: "Customer.cs in Shop", or the solution when no file is open.</summary>
    [ObservableProperty]
    public partial string Context { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<TypeFileScopeOption> Scopes { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand))]
    public partial TypeFileScopeOption? Scope { get; set; }

    /// <summary>On by default: XAML that names a moved type, by xmlns or x:Class, changes with it.</summary>
    [ObservableProperty]
    public partial bool UpdateXaml { get; set; } = true;

    public string Error => Scope is null ? "Choose which files to look at." : Scope.Unavailable ?? "";

    partial void OnScopeChanged(TypeFileScopeOption? value) => OnPropertyChanged(nameof(Error));

    /// <summary>
    /// Opens the form for the file at <paramref name="path"/> (null when no file is open) in the project at
    /// <paramref name="projectPath"/>, and completes with the request, or null when it was cancelled.
    /// </summary>
    public Task<TypeFileSyncRequest?> ShowAsync(string? path, string? projectPath, string? projectName)
    {
        _completion?.TrySetResult(null);
        _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _path = path;
        _projectPath = projectPath;
        var isCode = path is not null && path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
        var noFile = path is null ? "Open a file first." : null;
        Scopes =
        [
            new(TypeFileScope.CurrentFile, path is null ? "Current file" : $"Current file ({Path.GetFileName(path)})", noFile ?? (isCode ? null : "The current file is not a C# file.")),
            new(TypeFileScope.CurrentFolder, path is null ? "Current folder" : $"Current folder ({Path.GetFileName(Path.GetDirectoryName(path))})", noFile),
            new(TypeFileScope.CurrentProject, projectName is null ? "Current project" : $"Current project ({projectName})", noFile),
            new(TypeFileScope.Solution, "Whole solution")
        ];
        // The last choice is kept while it still applies; otherwise the narrowest scope that does.
        var previous = Scope?.Scope;
        Scope = Scopes.FirstOrDefault(option => option.Scope == previous && option.IsAvailable)
            ?? Scopes.FirstOrDefault(option => option.Scope == TypeFileScope.CurrentProject && option.IsAvailable)
            ?? Scopes[^1];
        Context = path is null ? "No file is open, so the whole solution is looked at."
            : projectName is null ? Path.GetFileName(path) : $"{Path.GetFileName(path)} in {projectName}";
        IsOpen = true;
        return _completion.Task;
    }

    /// <summary>What Preview sends to the language worker.</summary>
    public TypeFileSyncRequest Request() => new(Scope?.Scope ?? TypeFileScope.Solution, _path, _projectPath, UpdateXaml);

    private bool CanPreview() => Error.Length == 0;

    [RelayCommand(CanExecute = nameof(CanPreview))]
    private void Preview()
    {
        if (!CanPreview()) return;
        var request = Request();
        IsOpen = false;
        _completion?.TrySetResult(request);
    }

    [RelayCommand]
    private void Cancel()
    {
        IsOpen = false;
        _completion?.TrySetResult(null);
    }
}
