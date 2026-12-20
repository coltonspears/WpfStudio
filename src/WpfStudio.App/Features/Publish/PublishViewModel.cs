using System.Collections.ObjectModel;
using System.IO;
using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Projects.Publish;

namespace WpfStudio.App.Features.Publish;

/// <summary>An entry of the Profile list: a .pubxml of the project, or publishing without one.</summary>
public sealed record PublishProfileChoice(PublishProfileFile? File)
{
    public string Text => File is null ? "No profile: the options below" : File.IsSupported ? File.Name : File.Name + " (not supported here)";
    public string Name => File?.Name ?? "";
}

/// <summary>A target runtime as the dialog lists it.</summary>
public sealed record PublishRuntimeChoice(string Id)
{
    public string Text => Id.Length == 0 ? "Portable (any runtime with .NET installed)" : $"{PublishRuntimes.Describe(Id)} ({Id})";
}

public sealed record PublishSymbolsChoice(PublishDebugSymbols Value, string Text);

/// <summary>A file of the result or of the list to delete: its path in the folder and its size.</summary>
public sealed record PublishFileLine(string Path, string Size);

/// <summary>
/// Build > Publish: one project, a profile or none, the options as dropdowns and checks that only offer what the SDK accepts,
/// the exact command that will run, and the result. The rules live in Core (<see cref="PublishRules"/>); this keeps the form
/// valid as it changes and runs the publish through the shell, which owns the operation gate, the Output pane and Problems.
/// </summary>
public sealed partial class PublishViewModel : ObservableObject
{
    public const string FrameworkDependent = "Framework-dependent";
    public const string SelfContainedText = "Self-contained";
    private const int ListedFiles = 200;

    private readonly IPublishHost _host;
    private readonly IUserDialogService _dialogs;
    private readonly IFileDialogService _files;
    private readonly IDesktopService _desktop;
    private readonly IClipboardService _clipboard;
    private PublishProjectFacts? _facts;
    /// <summary>What the chosen profile (over the project) gives without options: the arguments pass only what differs from it.</summary>
    private PublishSettings? _baseline;
    private PublishSettings? _current;
    private bool _updating;
    private int _generation;
    private TaskCompletionSource<bool>? _deleteAnswer;

    public PublishViewModel(IPublishHost host, IUserDialogService dialogs, IFileDialogService files, IDesktopService desktop, IClipboardService clipboard)
    {
        _host = host;
        _dialogs = dialogs;
        _files = files;
        _desktop = desktop;
        _clipboard = clipboard;
        Runtimes = [.. PublishRuntimes.Windows.Select(id => new PublishRuntimeChoice(id))];
        Runtime = Runtimes[0];
        SymbolsChoice = SymbolChoices[0];
    }

    public ObservableCollection<WorkspaceProject> Projects { get; } = [];
    public ObservableCollection<PublishProfileChoice> Profiles { get; } = [];
    public ObservableCollection<string> Configurations { get; } = [];
    public ObservableCollection<string> Frameworks { get; } = [];
    public IReadOnlyList<string> Deployments { get; } = [FrameworkDependent, SelfContainedText];
    /// <summary>Portable is listed only while it can be chosen: framework-dependent and not a single file.</summary>
    public ObservableCollection<PublishRuntimeChoice> Runtimes { get; }

    public IReadOnlyList<PublishSymbolsChoice> SymbolChoices { get; } =
    [
        new(PublishDebugSymbols.Separate, "Separate files (.pdb beside the program)"),
        new(PublishDebugSymbols.Embedded, "Embedded in the program"),
        new(PublishDebugSymbols.None, "None"),
    ];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PublishCommand), nameof(SaveProfileCommand), nameof(SaveProfileAsCommand))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PublishCommand), nameof(SaveProfileCommand), nameof(SaveProfileAsCommand))]
    public partial bool IsPublishing { get; private set; }

    [ObservableProperty]
    public partial WorkspaceProject? SelectedProject { get; set; }

    [ObservableProperty]
    public partial PublishProfileChoice? SelectedProfile { get; set; }

    [ObservableProperty]
    public partial string Configuration { get; set; } = "Release";

    [ObservableProperty]
    public partial string TargetFramework { get; set; } = "";

    [ObservableProperty]
    public partial string Deployment { get; set; } = FrameworkDependent;

    [ObservableProperty]
    public partial PublishRuntimeChoice? Runtime { get; set; }

    [ObservableProperty]
    public partial bool SingleFile { get; set; }

    [ObservableProperty]
    public partial bool CompressSingleFile { get; set; }

    [ObservableProperty]
    public partial bool ReadyToRun { get; set; }

    [ObservableProperty]
    public partial bool Trimmed { get; set; }

    [ObservableProperty]
    public partial bool IncludeNativeLibraries { get; set; }

    [ObservableProperty]
    public partial PublishSymbolsChoice? SymbolsChoice { get; set; }

    [ObservableProperty]
    public partial string OutputFolder { get; set; } = "";

    [ObservableProperty]
    public partial bool DeleteExistingFiles { get; set; }

    /// <summary>What the dialog changed by itself after the last choice, such as picking win-x64 for a single file.</summary>
    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

    [ObservableProperty]
    public partial string Error { get; private set; } = "";

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial string CommandLine { get; private set; } = "";

    // The list to confirm before anything is deleted.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PublishCommand))]
    public partial bool IsConfirmingDelete { get; private set; }

    [ObservableProperty]
    public partial string DeleteSummary { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<PublishFileLine> DeleteFiles { get; private set; } = [];

    // The result of the last publish.
    [ObservableProperty]
    public partial bool HasResult { get; private set; }

    [ObservableProperty]
    public partial bool Succeeded { get; private set; }

    [ObservableProperty]
    public partial string ResultTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string ResultFolder { get; private set; } = "";

    [ObservableProperty]
    public partial string ResultSummary { get; private set; } = "";

    [ObservableProperty]
    public partial string ResultExecutable { get; private set; } = "";

    [ObservableProperty]
    public partial string Comparison { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<PublishFileLine> LargestFiles { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Errors { get; private set; } = [];

    /// <summary>The settings as they stand, made valid; null until a project is loaded.</summary>
    public PublishSettings? Settings => _current;

    /// <summary>The arguments Publish runs now: the command line shown is made from these.</summary>
    public IReadOnlyList<string> Arguments
    {
        get
        {
            if (_facts is not { } facts || _current is not { } current || _baseline is not { } baseline) return [];
            try
            {
                return PublishCommandLine.Arguments(facts, current, baseline, ProfileFile?.Name, ProfileFile?.Directory);
            }
            // A folder that is not a path yet, while it is being typed; the folder's problem says so.
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return [];
            }
        }
    }

    private PublishProfileFile? ProfileFile => SelectedProfile?.File;
    public bool IsSelfContained => Deployment == SelfContainedText;
    public bool CanChooseDeployment => Unavailable(PublishField.Deployment) is null;
    public string DeploymentNote => Unavailable(PublishField.Deployment) ?? (IsSelfContained ? "Includes the .NET runtime: runs where .NET is not installed, and is larger." : "Needs the .NET runtime installed where it runs.");
    public bool CanSingleFile => Unavailable(PublishField.SingleFile) is null;
    public string SingleFileNote => Unavailable(PublishField.SingleFile) ?? "Bundles the program and its libraries into one .exe. Needs a target runtime.";
    public bool CanCompress => Unavailable(PublishField.CompressSingleFile) is null;
    public string CompressNote => Unavailable(PublishField.CompressSingleFile) ?? "A smaller file that starts a little slower.";
    public bool CanReadyToRun => Unavailable(PublishField.ReadyToRun) is null;
    public string ReadyToRunNote => Unavailable(PublishField.ReadyToRun) ?? "Compiled ahead of time: starts faster, but the output is larger.";
    public bool CanTrim => Unavailable(PublishField.Trim) is null;
    public string TrimNote => Unavailable(PublishField.Trim) ?? "Removes code the program does not use. Test the trimmed program: reflection can need code that looks unused.";
    public bool CanIncludeNativeLibraries => Unavailable(PublishField.NativeLibraries) is null;
    public string NativeLibrariesNote => Unavailable(PublishField.NativeLibraries) ?? "Puts native libraries inside the single file too; they are unpacked when it starts.";
    public string ProjectProblem => Problem(PublishField.Project);
    public string ProfileProblem => ProfileFile?.Problem ?? "";
    public string ConfigurationProblem => Problem(PublishField.Configuration);
    public string FrameworkProblem => Problem(PublishField.TargetFramework);
    public string RuntimeProblem => Problem(PublishField.Runtime);
    public string FolderProblem => Problem(PublishField.OutputFolder);
    /// <summary>Why Publish cannot start while another operation runs; empty otherwise.</summary>
    public string BusyNote => _host.IsBusy && !IsPublishing ? "A build or another operation is running. Publish when it has finished." : "";
    public string FolderHint => _facts is null ? "" : "Relative to the project folder. Without a profile, the default is " + PublishSettings.DefaultOutputFolder(Configuration, TargetFramework, Runtime?.Id ?? "") + ".";

    private string? Unavailable(PublishField field) => _facts is { } facts && _current is { } current ? PublishRules.Unavailable(field, current, facts) : null;
    private IReadOnlyList<PublishProblem> Problems => _facts is { } facts && _current is { } current ? PublishRules.Check(current, facts, ProfileFile?.Directory) : [];
    private string Problem(PublishField field) => string.Join(" ", Problems.Where(problem => problem.Field == field).Select(problem => problem.Reason));

    /// <summary>Opens the dialog for <paramref name="projectPath"/>, else the startup project, else the first that builds a program.</summary>
    public async Task OpenAsync(string? projectPath)
    {
        if (!IsPublishing) HasResult = false;
        Error = "";
        Notice = "";
        Status = "";
        IsOpen = true;
        _updating = true;
        try
        {
            Projects.Clear();
            foreach (var project in _host.WorkspaceProjects.Where(project => project.IsExecutable).OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase)) Projects.Add(project);
            Configurations.Clear();
            foreach (var configuration in _host.Configurations) Configurations.Add(configuration);
            if (!Configurations.Contains("Release")) Configurations.Add("Release");
        }
        finally
        {
            _updating = false;
        }
        if (Projects.Count == 0)
        {
            Error = "No project in this workspace builds a program to publish. Open a solution with an application project.";
            return;
        }
        var chosen = Projects.FirstOrDefault(project => Same(project.ProjectPath, projectPath))
            ?? Projects.FirstOrDefault(project => Same(project.ProjectPath, _host.StartupProject?.ProjectPath)) ?? Projects[0];
        if (ReferenceEquals(chosen, SelectedProject) && _facts is not null && Same(_facts.ProjectPath, chosen.ProjectPath))
        {
            await LoadProjectAsync(chosen, ProfileFile?.Name);
            return;
        }
        _updating = true;
        SelectedProject = chosen;
        _updating = false;
        await LoadProjectAsync(chosen, null);
    }

    private static bool Same(string? first, string? second) => first is not null && second is not null && string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    partial void OnSelectedProjectChanged(WorkspaceProject? value)
    {
        if (_updating || value is null) return;
        LoadProjectAsync(value, null).Forget(ShowFault);
    }

    private void ShowFault(Exception fault) => Error = fault.Message;

    /// <summary>Reads the project file and its profiles off the UI thread; a later choice of project wins over an earlier read.</summary>
    private async Task LoadProjectAsync(WorkspaceProject project, string? profileName)
    {
        var generation = ++_generation;
        IsLoading = true;
        Error = "";
        try
        {
            PublishProjectFacts facts;
            IReadOnlyList<PublishProfileFile> profiles;
            try
            {
                facts = await Task.Run(() => PublishProjectFacts.Read(project.ProjectPath));
                profiles = await PublishProfiles.ListAsync(facts.ProjectDirectory, CancellationToken.None);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException or InvalidOperationException)
            {
                if (generation != _generation) return;
                _facts = null;
                _current = null;
                Error = $"{project.Name} could not be read: {exception.Message}";
                Refresh();
                return;
            }
            if (generation != _generation) return;
            _facts = facts;
            _updating = true;
            try
            {
                Frameworks.Clear();
                foreach (var framework in facts.TargetFrameworks.Count > 0 ? facts.TargetFrameworks : project.TargetFramework is { } own ? [own] : []) Frameworks.Add(framework);
                Profiles.Clear();
                Profiles.Add(new(null));
                foreach (var profile in profiles) Profiles.Add(new(profile));
                SelectedProfile = Profiles.FirstOrDefault(choice => choice.File is not null && string.Equals(choice.Name, profileName, StringComparison.OrdinalIgnoreCase))
                    ?? (profileName is null ? Profiles.FirstOrDefault(choice => choice.File is { IsSupported: true }) : null) ?? Profiles[0];
            }
            finally
            {
                _updating = false;
            }
            ApplyProfile();
        }
        finally
        {
            if (generation == _generation) IsLoading = false;
        }
    }

    partial void OnSelectedProfileChanged(PublishProfileChoice? value)
    {
        if (_updating) return;
        ApplyProfile();
    }

    /// <summary>Starts the form from the chosen profile over the project's own settings, or from the project's alone.</summary>
    private void ApplyProfile()
    {
        if (_facts is not { } facts) return;
        Notice = "";
        PublishSettings start;
        if (ProfileFile is { IsSupported: true } file)
        {
            try
            {
                _baseline = PublishProfiles.Apply(facts.Baseline, file);
            }
            catch (Exception exception) when (exception is XmlException or InvalidOperationException)
            {
                Error = $"{file.Name} could not be read: {exception.Message}";
                _baseline = facts.Baseline;
            }
            start = _baseline;
        }
        else
        {
            _baseline = facts.Baseline;
            var configuration = Configurations.Contains("Release") ? "Release" : Configurations.FirstOrDefault() ?? "Release";
            start = facts.Baseline with { Configuration = configuration };
            start = start with { OutputFolder = start.DefaultOutputFolder() };
        }
        _current = null;
        Show(start);
        Update(fromProfile: true);
    }

    /// <summary>Puts settings into the form's controls without treating it as the user's change.</summary>
    private void Show(PublishSettings settings)
    {
        _updating = true;
        try
        {
            if (settings.Configuration.Length > 0 && !Configurations.Contains(settings.Configuration)) Configurations.Add(settings.Configuration);
            Configuration = settings.Configuration;
            if (settings.TargetFramework.Length > 0 && !Frameworks.Contains(settings.TargetFramework)) Frameworks.Add(settings.TargetFramework);
            TargetFramework = settings.TargetFramework;
            Deployment = settings.SelfContained ? SelfContainedText : FrameworkDependent;
            // The runtime is chosen before Portable is taken out of the list, so the list never loses its selection.
            var runtime = Runtimes.FirstOrDefault(choice => string.Equals(choice.Id, settings.RuntimeIdentifier, StringComparison.OrdinalIgnoreCase));
            if (runtime is null)
            {
                runtime = new(settings.RuntimeIdentifier);
                Runtimes.Insert(settings.IsPortable ? 0 : Runtimes.Count, runtime);
            }
            Runtime = runtime;
            var portableAllowed = PublishRules.RuntimeChoices(settings).Contains(PublishRuntimes.Portable);
            var portable = Runtimes.FirstOrDefault(choice => choice.Id.Length == 0);
            if (portableAllowed && portable is null) Runtimes.Insert(0, new(PublishRuntimes.Portable));
            else if (!portableAllowed && portable is not null && !ReferenceEquals(portable, Runtime)) Runtimes.Remove(portable);
            SingleFile = settings.SingleFile;
            CompressSingleFile = settings.CompressSingleFile;
            ReadyToRun = settings.ReadyToRun;
            Trimmed = settings.Trimmed;
            IncludeNativeLibraries = settings.IncludeNativeLibraries;
            SymbolsChoice = SymbolChoices.First(choice => choice.Value == settings.DebugSymbols);
            OutputFolder = settings.OutputFolder;
            DeleteExistingFiles = settings.DeleteExistingFiles;
        }
        finally
        {
            _updating = false;
        }
    }

    private PublishSettings Read() => new(Configuration ?? "", TargetFramework ?? "", IsSelfContained, Runtime?.Id ?? "", SingleFile, CompressSingleFile, ReadyToRun, Trimmed,
        IncludeNativeLibraries, SymbolsChoice?.Value ?? PublishDebugSymbols.Separate, OutputFolder ?? "", DeleteExistingFiles);

    /// <summary>After any change: keeps the settings valid, says what the dialog changed by itself, and refreshes the command.</summary>
    private void Update(bool fromProfile = false)
    {
        if (_facts is not { } facts)
        {
            Refresh();
            return;
        }
        var previous = _current;
        var settings = Read();
        var (adjusted, notice) = PublishRules.Adjust(settings, facts);
        // The folder follows the configuration, framework and runtime while it is still their default.
        if (previous is not null && string.Equals(adjusted.OutputFolder, previous.DefaultOutputFolder(), StringComparison.OrdinalIgnoreCase))
            adjusted = adjusted with { OutputFolder = adjusted.DefaultOutputFolder() };
        _current = adjusted;
        if (adjusted != settings || fromProfile) Show(adjusted);
        Notice = notice is null ? "" : fromProfile ? "The profile asks for a combination that cannot be published as it is. " + notice : notice;
        Refresh();
    }

    private void Refresh()
    {
        CommandLine = Arguments is { Count: > 0 } arguments ? PublishCommandLine.Display(arguments) : "";
        foreach (var name in (string[])[nameof(IsSelfContained), nameof(CanChooseDeployment), nameof(DeploymentNote), nameof(CanSingleFile), nameof(SingleFileNote), nameof(CanCompress), nameof(CompressNote),
            nameof(CanReadyToRun), nameof(ReadyToRunNote), nameof(CanTrim), nameof(TrimNote), nameof(CanIncludeNativeLibraries), nameof(NativeLibrariesNote), nameof(ProjectProblem), nameof(ProfileProblem),
            nameof(ConfigurationProblem), nameof(FrameworkProblem), nameof(RuntimeProblem), nameof(FolderProblem), nameof(BusyNote), nameof(FolderHint), nameof(Settings), nameof(Arguments)])
            OnPropertyChanged(name);
        PublishCommand.NotifyCanExecuteChanged();
        SaveProfileCommand.NotifyCanExecuteChanged();
        SaveProfileAsCommand.NotifyCanExecuteChanged();
    }

    private void Changed()
    {
        if (!_updating) Update();
    }

    partial void OnConfigurationChanged(string value) => Changed();
    partial void OnTargetFrameworkChanged(string value) => Changed();
    partial void OnDeploymentChanged(string value) => Changed();

    partial void OnRuntimeChanged(PublishRuntimeChoice? value)
    {
        if (value is null && !_updating)
        {
            _updating = true;
            Runtime = Runtimes.FirstOrDefault();
            _updating = false;
        }
        Changed();
    }

    partial void OnSingleFileChanged(bool value) => Changed();
    partial void OnCompressSingleFileChanged(bool value) => Changed();
    partial void OnReadyToRunChanged(bool value) => Changed();
    partial void OnTrimmedChanged(bool value) => Changed();
    partial void OnIncludeNativeLibrariesChanged(bool value) => Changed();
    partial void OnSymbolsChoiceChanged(PublishSymbolsChoice? value) => Changed();
    partial void OnOutputFolderChanged(string value) => Changed();
    partial void OnDeleteExistingFilesChanged(bool value) => Changed();

    /// <summary>The shell's operation gate opened or closed.</summary>
    public void HostBusyChanged()
    {
        OnPropertyChanged(nameof(BusyNote));
        PublishCommand.NotifyCanExecuteChanged();
    }

    private bool CanPublish() => _facts is not null && _current is not null && !IsLoading && !IsPublishing && !IsConfirmingDelete && !_host.IsBusy
        && ProfileFile is not { IsSupported: false } && Problems.Count == 0;

    [RelayCommand(IncludeCancelCommand = true, CanExecute = nameof(CanPublish))]
    private async Task PublishAsync(CancellationToken cancel)
    {
        try
        {
            await PublishCoreAsync(cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Status = "Publish cancelled.";
        }
        // One failure, such as dotnet missing from PATH, is shown in the dialog rather than taking the IDE down.
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Succeeded = false;
            ResultTitle = "Publish did not run";
            ResultFolder = "";
            ResultSummary = exception.Message;
            ResultExecutable = "";
            Comparison = "";
            LargestFiles = [];
            Errors = [];
            HasResult = true;
        }
    }

    private async Task PublishCoreAsync(CancellationToken cancel)
    {
        if (_facts is not { } facts || _current is not { } settings) return;
        Error = "";
        Status = "";
        HasResult = false;
        var arguments = Arguments;
        var profile = ProfileFile;
        var folder = PublishPaths.Resolve(settings.OutputFolder, facts.ProjectDirectory, settings, profile?.Directory);
        var history = await _host.LoadHistoryAsync(cancel);
        PublishCleanupPlan? plan = null;
        if (settings.DeleteExistingFiles)
        {
            var guarded = _host.GuardedFolders;
            var written = PublishHistoryRecord.WrittenTo(history, folder);
            plan = await Task.Run(() => PublishFolderSafety.Plan(folder, facts.ProjectDirectory, guarded, PublishFolderListing.Read(folder), written), cancel);
            if (plan.IsRefused)
            {
                Error = plan.Refusal!;
                return;
            }
            if (plan.Files.Count > 0 && !await ConfirmDeleteAsync(plan, cancel))
            {
                Status = "Nothing was deleted or published.";
                return;
            }
        }
        var label = $"Publish {facts.Name}" + (profile is null ? "" : $" ({profile.Name})");
        PublishFolderListing? before = null;
        var request = new PublishRunRequest(facts.ProjectPath, label, arguments, async token =>
        {
            if (plan is { Files.Count: > 0 } confirmed)
            {
                var deleted = await Task.Run(() => PublishFolderSafety.Delete(confirmed, PublishFolderListing.Read(folder)), token);
                Status = $"Deleted {deleted:N0} old {(deleted == 1 ? "file" : "files")}.";
            }
            // Read inside the operation, just before the publish starts: afterwards only files that are new or changed since, and
            // files earlier publishes wrote, count as this publish's. Unreadable, nothing new is counted, so nothing can be deleted later.
            try
            {
                before = await Task.Run(() => PublishFolderListing.Read(folder), token);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                before = null;
            }
            return true;
        });
        IsPublishing = true;
        OnPropertyChanged(nameof(BusyNote));
        BuildResult? result;
        try
        {
            result = await _host.PublishAsync(request, cancel);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ShowFailure(label, folder, exception.Message, []);
            return;
        }
        finally
        {
            IsPublishing = false;
            OnPropertyChanged(nameof(BusyNote));
        }
        if (result is null)
        {
            Status = _host.IsBusy ? "Another operation is running: publish when it has finished." : "The publish did not start.";
            return;
        }
        if (result.Cancelled)
        {
            Status = "Publish cancelled.";
            return;
        }
        if (result.ExitCode != 0)
        {
            var errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity.Equals("Error", StringComparison.OrdinalIgnoreCase)).Take(5).Select(Describe).ToArray();
            ShowFailure(label, folder, errors.Length > 0 ? "" : $"dotnet publish ended with exit code {result.ExitCode}. The Output pane has its log.", errors);
            return;
        }
        await ShowSuccessAsync(label, folder, PublishHistoryRecord.KeyOf(facts.ProjectPath, profile?.Name), facts.AssemblyName, history, before);
    }

    private static string Describe(WorkspaceDiagnostic diagnostic) =>
        (diagnostic.Path is { Length: > 0 } path ? $"{Path.GetFileName(path)}({diagnostic.Line}): " : "") + (diagnostic.Id.Length > 0 ? diagnostic.Id + ": " : "") + diagnostic.Message;

    private async Task<bool> ConfirmDeleteAsync(PublishCleanupPlan plan, CancellationToken cancel)
    {
        DeleteFiles = [.. plan.Files.OrderBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase).Take(ListedFiles).Select(file => new PublishFileLine(file.RelativePath, PublishSummary.FormatSize(file.Length)))];
        DeleteSummary = $"{plan.Files.Count:N0} {(plan.Files.Count == 1 ? "file" : "files")} ({PublishSummary.FormatSize(plan.Bytes)}) from an earlier publish will be deleted from {plan.Folder} before publishing."
            + (plan.Files.Count > ListedFiles ? $" The first {ListedFiles} are listed." : "");
        _deleteAnswer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IsConfirmingDelete = true;
        try
        {
            using var registration = cancel.Register(() => _deleteAnswer?.TrySetResult(false));
            return await _deleteAnswer.Task;
        }
        finally
        {
            IsConfirmingDelete = false;
            _deleteAnswer = null;
            DeleteFiles = [];
        }
    }

    [RelayCommand]
    private void ConfirmDelete() => _deleteAnswer?.TrySetResult(true);

    [RelayCommand]
    private void KeepFiles() => _deleteAnswer?.TrySetResult(false);

    private void ShowFailure(string label, string folder, string message, IReadOnlyList<string> errors)
    {
        Succeeded = false;
        ResultTitle = label + " failed";
        ResultFolder = folder;
        ResultSummary = message;
        ResultExecutable = "";
        Comparison = "";
        LargestFiles = [];
        Errors = errors;
        HasResult = true;
        Status = "";
    }

    private async Task ShowSuccessAsync(string label, string folder, string key, string assemblyName, IReadOnlyList<PublishHistoryRecord> history, PublishFolderListing? before)
    {
        var listing = await Task.Run(() => PublishFolderListing.Read(folder));
        var output = PublishOwnership.Of(before, listing, PublishHistoryRecord.WrittenTo(history, folder));
        // The card describes what this publish wrote; without the folder as it was before, it can only describe the whole folder.
        var summary = PublishSummary.Of(output.Known ? output.Written : listing.Files, assemblyName);
        var previous = history.FirstOrDefault(record => string.Equals(record.Key, key, StringComparison.Ordinal));
        Succeeded = true;
        ResultTitle = label + " succeeded";
        ResultFolder = folder;
        ResultSummary = !listing.Exists ? "The folder was not found after publishing."
            : !output.Known ? $"The folder holds {summary.Describe()}. It could not be read before publishing, so this publish's files are not told apart from others there and are not recorded: Delete existing files first will not delete them."
            : summary.Describe() + " from this publish."
                + (output.Others.Count > 0 ? $" The folder also holds {output.Others.Count:N0} {(output.Others.Count == 1 ? "file" : "files")} it did not write, which {(output.Others.Count == 1 ? "is" : "are")} left alone." : "");
        ResultExecutable = summary.Executable is { } executable ? "Program: " + executable : "";
        Comparison = output.Known ? PublishHistoryRecord.Compare(previous, summary) ?? "" : "";
        LargestFiles = [.. summary.Largest.Select(file => new PublishFileLine(file.RelativePath, PublishSummary.FormatSize(file.Length)))];
        Errors = [];
        HasResult = true;
        if (listing.Exists && output.Known)
        {
            // Kept so the next publish can be compared, and so "Delete existing files first" knows which files a publish wrote:
            // only those, never a file that was in the folder before and that the publish did not change.
            var records = PublishHistoryRecord.With(history, PublishHistoryRecord.Create(key, folder, DateTimeOffset.Now, output.Written));
            try
            {
                await _host.SaveHistoryAsync(records);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Status = "This publish was not recorded for the next comparison: " + exception.Message;
            }
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (ResultFolder.Length > 0 && Directory.Exists(ResultFolder)) _desktop.Reveal(ResultFolder); else Status = "The folder does not exist.";
    }

    [RelayCommand]
    private void CopyPath() => Status = _clipboard.TrySetText(ResultFolder) ? "Copied the folder path." : "The clipboard is in use by another application. Try again.";

    [RelayCommand]
    private void CopyCommandLine() => Status = _clipboard.TrySetText(CommandLine) ? "Copied the command." : "The clipboard is in use by another application. Try again.";

    [RelayCommand]
    private void ShowProblems()
    {
        IsOpen = false;
        _host.ShowProblems();
    }

    [RelayCommand]
    private void DismissResult() => HasResult = false;

    [RelayCommand]
    private void Close()
    {
        _deleteAnswer?.TrySetResult(false);
        IsOpen = false;
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (_facts is not { } facts) return;
        var current = facts.ProjectDirectory;
        if (_current is { } settings && PublishRules.OutputFolderProblem(settings.OutputFolder, facts.ProjectDirectory, settings, ProfileFile?.Directory) is null)
            current = PublishPaths.Resolve(settings.OutputFolder, facts.ProjectDirectory, settings, ProfileFile?.Directory);
        var chosen = await _files.OpenFolderAsync("Publish to", Directory.Exists(current) ? current : facts.ProjectDirectory);
        if (chosen is null) return;
        // A folder inside the project is written relative to it, as Visual Studio writes PublishDir.
        OutputFolder = PublishPaths.IsInside(chosen, facts.ProjectDirectory) && !PublishPaths.Same(chosen, facts.ProjectDirectory)
            ? Path.GetRelativePath(facts.ProjectDirectory, chosen) + Path.DirectorySeparatorChar : PublishPaths.Trim(chosen) + Path.DirectorySeparatorChar;
    }

    private bool CanSaveProfile() => _facts is not null && _current is not null && !IsLoading && !IsPublishing && ProfileFile is { IsSupported: true };
    private bool CanSaveProfileAs() => _facts is not null && _current is not null && !IsLoading && !IsPublishing;

    /// <summary>Writes the options into the chosen profile, changing only the values that differ.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveProfile))]
    private Task SaveProfileAsync() => ProfileFile is { IsSupported: true } file ? SaveToAsync(file.Path) : Task.CompletedTask;

    /// <summary>Writes the options as a new profile, or into an existing one of that name after asking.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveProfileAs))]
    private async Task SaveProfileAsAsync()
    {
        if (_facts is not { } facts) return;
        var name = await _dialogs.PromptAsync("Save publish profile", "Profile name (saved in Properties\\PublishProfiles):", ProfileFile?.Name is { Length: > 0 } shown ? shown + " copy" : "FolderProfile");
        if (name is null) return;
        name = name.Trim();
        if (!PublishProfiles.IsValidName(name))
        {
            Error = "Use letters, digits, spaces, dots, dashes and underscores for a profile name.";
            return;
        }
        var path = PublishProfiles.PathOf(facts.ProjectDirectory, name);
        if (File.Exists(path))
        {
            var existing = Profiles.FirstOrDefault(choice => choice.File is { } file && string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase))?.File;
            if (existing is { IsSupported: false })
            {
                Error = $"{name}.pubxml publishes another way and cannot be changed here. Choose another name.";
                return;
            }
            if (!await _dialogs.ConfirmAsync("Save publish profile", $"{name}.pubxml exists. Write these options into it? Anything else in the file stays as it is.")) return;
        }
        await SaveToAsync(path);
    }

    private async Task SaveToAsync(string path)
    {
        if (_facts is not { } facts || _current is not { } settings || SelectedProject is not { } project) return;
        Error = "";
        try
        {
            var saved = await PublishProfiles.SaveAsync(path, settings, facts.Baseline, CancellationToken.None);
            await _host.ProfileWrittenAsync(path);
            Status = $"Saved {Path.GetFileName(path)}.";
            await LoadProjectAsync(project, saved.Name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or XmlException)
        {
            Error = $"{Path.GetFileName(path)} was not saved: {exception.Message}";
        }
    }

    /// <summary>The workspace closed or changed: the projects shown are gone.</summary>
    public void WorkspaceClosed()
    {
        if (IsPublishing) return;
        _deleteAnswer?.TrySetResult(false);
        IsOpen = false;
        HasResult = false;
        _facts = null;
        _current = null;
        _baseline = null;
        _generation++;
        Projects.Clear();
        Profiles.Clear();
        Frameworks.Clear();
        Refresh();
    }
}
