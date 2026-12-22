using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.ChoiceInputs;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Projects;
using WpfStudio.Workspace.Runtimes;

namespace WpfStudio.App.Features.ProjectProperties;

/// <summary>
/// The project properties overlay: a project's settings page by page, each a choice where the valid values are known, and
/// its launch profiles. Nothing is written until Apply, which shows the change to the project file and launchSettings.json
/// in the change review, writes only what was reviewed, checks the files read back as intended, and refreshes the model.
/// </summary>
public sealed partial class ProjectPropertiesViewModel : ObservableObject
{
    private readonly IProjectPropertiesHost _host;
    private readonly IFileDialogService _files;
    private readonly IClipboardService _clipboard;
    private readonly Func<string, Task<(IReadOnlyList<string> Sdks, IReadOnlyList<string> Packs)>> _readInventory;
    private readonly List<ProjectPropertyRow> _rows = [];
    private ProjectPropertyDocument? _document;
    private LaunchSettingsDocument? _launch;
    private string _launchText = "";
    private bool _launchDirty;
    private Task<(IReadOnlyList<string> Sdks, IReadOnlyList<string> Packs)>? _inventory;
    private CancellationTokenSource? _loadCancel;
    private int _loadGeneration;
    private bool _revertingSelection;
    private bool _applying;

    /// <param name="readInventory">The installed SDK versions and .NET Framework targeting packs, for a project folder; by default asked of dotnet and the disk.</param>
    public ProjectPropertiesViewModel(IProjectPropertiesHost host, IFileDialogService files, IClipboardService clipboard,
        Func<string, Task<(IReadOnlyList<string> Sdks, IReadOnlyList<string> Packs)>>? readInventory = null)
    {
        _host = host;
        _files = files;
        _clipboard = clipboard;
        _readInventory = readInventory ?? ReadInventoryAsync;
    }

    public static string DebugPage => ProjectPropertyCatalog.DebugPage;
    public IReadOnlyList<string> Pages { get; } = [.. ProjectPropertyCatalog.Pages, ProjectPropertyCatalog.DebugPage];
    public ObservableCollection<WorkspaceProject> Projects { get; } = [];
    public ObservableCollection<ProjectPropertyRow> PageRows { get; } = [];
    public ObservableCollection<LaunchProfileItem> Profiles { get; } = [];
    public IReadOnlyList<string> PublishConfigurations { get; } = ["Release", "Debug"];

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial WorkspaceProject? SelectedProject { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDebugPage), nameof(IsPublishPage), nameof(PageIntro), nameof(ShowsProperties), nameof(ShowsProfiles))]
    public partial string SelectedPage { get; set; } = ProjectPropertyCatalog.ApplicationPage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoaded), nameof(ShowsProperties), nameof(ShowsProfiles))]
    public partial bool IsLoading { get; private set; }

    /// <summary>Why the project could not be shown, such as a project file that is not valid XML.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoaded), nameof(ShowsProperties), nameof(ShowsProfiles))]
    public partial string LoadError { get; private set; } = "";

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial string ProjectKind { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool HasChanges { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial int ErrorCount { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DuplicateProfileCommand), nameof(DeleteProfileCommand), nameof(MakeDefaultProfileCommand))]
    public partial LaunchProfileItem? SelectedProfile { get; set; }

    /// <summary>Why launch profiles cannot be edited here: a legacy project, or a launchSettings.json that is not valid JSON.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditProfiles))]
    public partial string LaunchError { get; private set; } = "";

    [ObservableProperty]
    public partial string LaunchFileNote { get; private set; } = "";

    [ObservableProperty]
    public partial string PublishConfiguration { get; set; } = "Release";

    partial void OnPublishConfigurationChanged(string value) => NotifyPublish();

    public bool IsLoaded => !IsLoading && LoadError.Length == 0 && _document != null;
    public bool IsDebugPage => SelectedPage == ProjectPropertyCatalog.DebugPage;
    public bool ShowsProperties => IsLoaded && !IsDebugPage;
    public bool ShowsProfiles => IsLoaded && IsDebugPage;
    /// <summary>The Publish page of an SDK-style project, which is the kind dotnet publish can publish.</summary>
    public bool IsPublishPage => SelectedPage == ProjectPropertyCatalog.PublishPage && _document?.IsSdkStyle == true;
    public bool CanEditProfiles => LaunchError.Length == 0;
    public string Summary => !HasChanges ? "No changes" : ErrorCount > 0 ? $"{ErrorCount} value{(ErrorCount == 1 ? "" : "s")} to correct before applying" : "Changes are shown for review before they are written";

    public string PageIntro => SelectedPage switch
    {
        ProjectPropertyCatalog.ApplicationPage => "What the project builds, for which framework, and how the program presents itself.",
        ProjectPropertyCatalog.BuildPage => "How the compiler treats the code. Values set per configuration in the project file are shown but not changed here.",
        ProjectPropertyCatalog.PackagePage => "Versions and the details shown in the file's properties and the NuGet package.",
        ProjectPropertyCatalog.PublishPage => "How dotnet publish packages the program for others to run.",
        ProjectPropertyCatalog.SigningPage => "A strong name for the assembly.",
        _ => "How Run and Debug start the program: the profiles in Properties\\launchSettings.json.",
    };

    // ------------------------------------------------------------------ Opening and loading

    /// <summary>Opens the overlay on a project, or on the first project when the path is null or not part of the workspace.</summary>
    public async Task OpenAsync(string? projectPath)
    {
        Projects.Clear();
        foreach (var project in _host.WorkspaceProjects) Projects.Add(project);
        if (Projects.Count == 0)
        {
            _host.ReportStatus("Open a solution or project first");
            return;
        }
        var target = Projects.FirstOrDefault(project => projectPath != null && project.ProjectPath.Equals(projectPath, StringComparison.OrdinalIgnoreCase)) ?? Projects[0];
        // Asked again while open, for another project: the changes on screen are not dropped without a word.
        if (IsOpen && HasChanges && SelectedProject is { } shown && shown.ProjectPath != target.ProjectPath)
        {
            Status = $"Apply or undo the changes to {shown.Name} first, or choose {target.Name} in the project list.";
            return;
        }
        IsOpen = true;
        if (ReferenceEquals(SelectedProject, target) || SelectedProject?.ProjectPath == target.ProjectPath)
        {
            _revertingSelection = true;
            SelectedProject = target;
            _revertingSelection = false;
            if (!HasChanges) await LoadAsync();
        }
        else
        {
            _revertingSelection = true;
            SelectedProject = target;
            _revertingSelection = false;
            await LoadAsync();
        }
    }

    /// <summary>Closes the overlay when the workspace it shows goes away.</summary>
    public void WorkspaceClosed()
    {
        _loadCancel?.Cancel();
        IsOpen = false;
        Projects.Clear();
        Clear();
        _inventory = null;
    }

    partial void OnSelectedProjectChanged(WorkspaceProject? oldValue, WorkspaceProject? newValue)
    {
        if (_revertingSelection || newValue == null) return;
        SwitchProjectAsync(oldValue).Forget(Report);
    }

    private async Task SwitchProjectAsync(WorkspaceProject? previous)
    {
        if (HasChanges && previous != null && !await _host.Dialogs.ConfirmAsync("Discard changes", $"Discard the changes to {previous.Name}'s properties?"))
        {
            _revertingSelection = true;
            SelectedProject = previous;
            _revertingSelection = false;
            return;
        }
        await LoadAsync();
    }

    partial void OnSelectedPageChanged(string value) => ShowPage();

    private void Clear()
    {
        foreach (var row in _rows) row.Changed -= RowChanged;
        _rows.Clear();
        PageRows.Clear();
        foreach (var profile in Profiles) profile.Changed -= ProfileChanged;
        Profiles.Clear();
        SelectedProfile = null;
        _document = null;
        _launch = null;
        _launchText = "";
        _launchDirty = false;
        LoadError = "";
        LaunchError = "";
        LaunchFileNote = "";
        ProjectKind = "";
        Recount();
    }

    private string ProjectPath => SelectedProject?.ProjectPath ?? "";
    private string ProjectDirectory => Path.GetDirectoryName(ProjectPath) ?? "";
    private string LaunchSettingsPath => Path.Combine(ProjectDirectory, "Properties", "launchSettings.json");

    /// <summary>Reads the project file and launch settings from disk. A load started later wins over one still running.</summary>
    private async Task LoadAsync()
    {
        _loadCancel?.Cancel();
        var cancel = _loadCancel = new CancellationTokenSource();
        var generation = ++_loadGeneration;
        Clear();
        if (SelectedProject is not { } project) return;
        IsLoading = true;
        Status = "";
        try
        {
            var path = project.ProjectPath;
            var directory = Path.GetDirectoryName(path)!;
            var (text, _, exists) = await VerifiedFileWriter.ReadAsync(path, cancel.Token);
            if (!exists) throw new FileNotFoundException($"{Path.GetFileName(path)} is no longer on disk.");
            var inherited = await Task.Run(() => InheritedProperties.Find(directory), cancel.Token);
            var document = ProjectPropertyDocument.Parse(text, inherited);
            var launchPath = Path.Combine(directory, "Properties", "launchSettings.json");
            var (launchText, _, launchExists) = await VerifiedFileWriter.ReadAsync(launchPath, cancel.Token);
            if (generation != _loadGeneration) return;
            _document = document;
            ProjectKind = document.IsSdkStyle ? "SDK-style project" : ".NET Framework project (legacy format)";
            BuildRows(document);
            LoadProfiles(document.IsSdkStyle, launchText, launchExists);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidOperationException)
        {
            if (generation != _loadGeneration) return;
            _document = null;
            LoadError = $"{project.Name} could not be read: {exception.Message} Fix the project file in the editor, then open its properties again.";
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(IsLoaded));
                OnPropertyChanged(nameof(ShowsProperties));
                OnPropertyChanged(nameof(ShowsProfiles));
            }
        }
        ShowPage();
        Recount();
        NotifyPublish();
        FillChoicesAsync(generation, cancel.Token).Forget(Report);
    }

    private void BuildRows(ProjectPropertyDocument document)
    {
        foreach (var descriptor in ProjectPropertyCatalog.For(document.IsSdkStyle))
        {
            var value = descriptor.Name == ProjectPropertyCatalog.FrameworksRow ? ProjectPropertyCatalog.ReadFrameworks(document) : document.Read(descriptor.Name);
            // Turning a framework off is only safe while the setting it would remove is one this page can change.
            if (descriptor.Name == ProjectPropertyCatalog.FrameworksRow && (!document.Read("TargetFramework").IsEditable || !document.Read("TargetFrameworks").IsEditable)
                && value.IsEditable)
                value = value with { Source = PropertySource.Conditioned, Note = "TargetFramework and TargetFrameworks are set in different ways here: edit the project file to change them." };
            var required = descriptor.Name is ProjectPropertyCatalog.FrameworksRow or "TargetFrameworkVersion";
            var row = new ProjectPropertyRow(descriptor, value, descriptor.Editor is PropertyEditor.File or PropertyEditor.Folder ? BrowseAsync : null, required);
            row.Changed += RowChanged;
            _rows.Add(row);
        }
        UpdateWindowsRows();
    }

    private ProjectPropertyRow? Row(string name) => _rows.FirstOrDefault(row => row.Name == name);

    /// <summary>The minimum Windows version rows only mean something for a -windows target framework.</summary>
    private void UpdateWindowsRows()
    {
        var windows = TargetFrameworkCatalog.IsWindows(Row(ProjectPropertyCatalog.FrameworksRow)?.Value);
        foreach (var name in new[] { "SupportedOSPlatformVersion", "TargetPlatformMinVersion" })
            if (Row(name) is { } row) row.IsVisible = windows || row.Value.Length > 0 || row.OriginalValue.Length > 0;
    }

    private void ShowPage()
    {
        OnPropertyChanged(nameof(IsPublishPage));
        PageRows.Clear();
        foreach (var row in _rows.Where(row => row.Descriptor.Page == SelectedPage)) PageRows.Add(row);
    }

    /// <summary>Lists that depend on what is installed or on the language service, filled in once known so opening stays quick.</summary>
    private async Task FillChoicesAsync(int generation, CancellationToken token)
    {
        if (_document == null) return;
        var projectPath = ProjectPath;
        var startup = _host.FindStartupObjectsAsync(projectPath, token);
        var (sdks, packs) = await (_inventory ??= _readInventory(ProjectDirectory));
        if (generation != _loadGeneration) return;
        if (Row(ProjectPropertyCatalog.FrameworksRow) is { } frameworks)
        {
            var list = TargetFrameworkCatalog.SdkFrameworks(sdks, packs);
            frameworks.SetSuggestions(list);
            frameworks.SetFrameworkOptions(list);
        }
        Row("TargetFrameworkVersion")?.SetSuggestions(TargetFrameworkCatalog.LegacyFrameworkVersions(packs));
        Row("LangVersion")?.SetChoices(TargetFrameworkCatalog.LanguageVersions(sdks).Select(version => new PropertyChoice(version, version switch
        {
            "latest" => "Latest released", "latestMajor" => "Latest major release", "preview" => "Preview (newest, may change)", _ => "C# " + version,
        })));
        IReadOnlyList<string> types;
        try
        {
            types = await startup;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or OperationCanceledException)
        {
            return;
        }
        if (generation == _loadGeneration) Row("StartupObject")?.SetSuggestions(types);
    }

    private void Report(Exception exception) => _host.ReportStatus("Project properties: " + exception.Message);

    private static async Task<(IReadOnlyList<string> Sdks, IReadOnlyList<string> Packs)> ReadInventoryAsync(string directory)
    {
        var referenceAssemblies = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Reference Assemblies", "Microsoft", "Framework", ".NETFramework");
        var packs = Task.Run(() => TargetFrameworkCatalog.FindFrameworkPacks(referenceAssemblies));
        IReadOnlyList<string> sdks;
        try
        {
            sdks = (await RuntimeRequirements.ReadInventoryAsync(directory, CancellationToken.None)).Sdks;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            sdks = [];
        }
        return (sdks, await packs);
    }

    // ------------------------------------------------------------------ Launch profiles

    private void LoadProfiles(bool isSdkStyle, string text, bool exists)
    {
        if (!isSdkStyle)
        {
            LaunchError = "A .NET Framework project in the legacy format has no launch profiles: Visual Studio keeps its start options in the .csproj.user file.";
            return;
        }
        try
        {
            _launch = LaunchSettingsDocument.Parse(text);
            _launchText = text;
            LaunchFileNote = exists ? @"Properties\launchSettings.json" : @"Properties\launchSettings.json does not exist yet; it is created when profiles are applied.";
            var profiles = _launch.ReadProfiles();
            foreach (var profile in profiles)
            {
                var item = new LaunchProfileItem(profile, profile.Name);
                item.Changed += ProfileChanged;
                item.CheckPaths(ProjectDirectory);
                Profiles.Add(item);
            }
            MarkDefault();
            SelectedProfile = Profiles.FirstOrDefault();
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or FormatException)
        {
            _launch = null;
            LaunchError = @"Properties\launchSettings.json is not valid JSON, so its profiles cannot be edited here: " + exception.Message;
        }
    }

    private void MarkDefault()
    {
        for (var i = 0; i < Profiles.Count; i++) Profiles[i].IsDefault = i == 0;
    }

    private void ProfileChanged()
    {
        _launchDirty = true;
        ValidateProfiles();
        Recount();
    }

    private void ValidateProfiles()
    {
        foreach (var profile in Profiles)
        {
            var name = profile.Name.Trim();
            profile.Error = name.Length == 0 ? "Give the profile a name."
                : Profiles.Count(other => string.Equals(other.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)) > 1 ? "Another profile has this name."
                : profile.IsExecutable && profile.ExecutablePath.Trim().Length == 0 ? "Choose the program this profile starts."
                : profile.EnvironmentVariables.Where(row => row.Name.Trim().Length > 0).GroupBy(row => row.Name.Trim(), StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1) ? "An environment variable is listed twice."
                : profile.EnvironmentVariables.Select(row => ChoiceInputEnvironment.Problem(row.Name, row.Value)).FirstOrDefault(problem => problem != null) ?? "";
        }
    }

    private bool HasProfile => SelectedProfile != null;

    [RelayCommand]
    private void AddProfile()
    {
        if (!CanEditProfiles || _document == null) return;
        var item = new LaunchProfileItem(new(UniqueName(SelectedProject?.Name ?? "Profile"), LaunchProfileItem.ProjectCommand, null, null, null, []), null);
        AddItem(item);
    }

    [RelayCommand(CanExecute = nameof(HasProfile))]
    private void DuplicateProfile()
    {
        if (SelectedProfile is not { } source) return;
        var data = source.ToData() with { Name = UniqueName(source.Name.Trim() + " copy") };
        AddItem(new LaunchProfileItem(data, null, source.OriginalName ?? source.CopyOf));
    }

    [RelayCommand(CanExecute = nameof(HasProfile))]
    private void DeleteProfile()
    {
        if (SelectedProfile is not { } profile) return;
        var index = Profiles.IndexOf(profile);
        profile.Changed -= ProfileChanged;
        Profiles.Remove(profile);
        MarkDefault();
        SelectedProfile = Profiles.Count == 0 ? null : Profiles[Math.Min(index, Profiles.Count - 1)];
        ProfileChanged();
    }

    /// <summary>Moves the profile first in the file, which makes it the one Run and dotnet run start by default.</summary>
    [RelayCommand(CanExecute = nameof(HasProfile))]
    private void MakeDefaultProfile()
    {
        if (SelectedProfile is not { } profile || Profiles.IndexOf(profile) == 0) return;
        Profiles.Move(Profiles.IndexOf(profile), 0);
        MarkDefault();
        ProfileChanged();
    }

    private void AddItem(LaunchProfileItem item)
    {
        item.Changed += ProfileChanged;
        item.CheckPaths(ProjectDirectory);
        Profiles.Add(item);
        MarkDefault();
        SelectedProfile = item;
        ProfileChanged();
    }

    private string UniqueName(string name)
    {
        var candidate = name;
        for (var number = 2; Profiles.Any(profile => string.Equals(profile.Name.Trim(), candidate, StringComparison.OrdinalIgnoreCase)); number++) candidate = $"{name} {number}";
        return candidate;
    }

    [RelayCommand]
    private async Task BrowseExecutableAsync()
    {
        if (SelectedProfile is not { } profile) return;
        var path = await _files.OpenFileAsync("Program to start", "Programs (*.exe)|*.exe|All files (*.*)|*.*", ProjectDirectory);
        if (path != null && ReferenceEquals(profile, SelectedProfile)) profile.ExecutablePath = path;
    }

    [RelayCommand]
    private async Task BrowseWorkingDirectoryAsync()
    {
        if (SelectedProfile is not { } profile) return;
        var path = await _files.OpenFolderAsync("Working folder", ProjectDirectory);
        if (path != null && ReferenceEquals(profile, SelectedProfile)) profile.WorkingDirectory = path;
    }

    // ------------------------------------------------------------------ Rows

    private void RowChanged(ProjectPropertyRow row)
    {
        // Rows hide through their own IsVisible, so the list is not rebuilt under a control being typed into.
        if (row.Name == ProjectPropertyCatalog.FrameworksRow) UpdateWindowsRows();
        if (row.Descriptor.Page == ProjectPropertyCatalog.PublishPage) NotifyPublish();
        Recount();
    }

    private void Recount()
    {
        HasChanges = _rows.Any(row => row.IsChanged) || _launchDirty;
        ErrorCount = _rows.Count(row => row.IsChanged && row.HasError) + Profiles.Count(profile => profile.Error.Length > 0);
        OnPropertyChanged(nameof(Summary));
    }

    /// <summary>A file or folder picked for a path row, written relative to the project as project files do.</summary>
    private async Task BrowseAsync(ProjectPropertyRow row)
    {
        var directory = ProjectDirectory;
        var current = row.Value.Length > 0 && !row.Value.Contains("$(", StringComparison.Ordinal) ? Path.GetDirectoryName(Path.Combine(directory, row.Value)) : directory;
        var path = row.Descriptor.Editor == PropertyEditor.Folder
            ? await _files.OpenFolderAsync(row.Label, Directory.Exists(current) ? current : directory)
            : await _files.OpenFileAsync(row.Label, row.Descriptor.FileFilter ?? "All files (*.*)|*.*", Directory.Exists(current) ? current : directory);
        if (path == null || !_rows.Contains(row)) return;
        var relative = Path.GetRelativePath(directory, path);
        if (row.Descriptor.Editor == PropertyEditor.Folder && !relative.EndsWith('\\') && !relative.EndsWith('/')) relative += "\\";
        row.Value = relative;
    }

    // ------------------------------------------------------------------ Publish

    private PublishOptions PublishOptions => new(PublishConfiguration, Row("RuntimeIdentifier")?.NewValue ?? "",
        Row("SelfContained")?.IsOn == true, Row("PublishSingleFile")?.IsOn == true, Row("PublishReadyToRun")?.IsOn == true);

    public string PublishCommandLine => SelectedProject == null ? "" : PublishCommand.CommandLine(ProjectPath, PublishOptions);
    public string PublishProblem => PublishCommand.Problem(PublishOptions) ?? "";

    private void NotifyPublish()
    {
        OnPropertyChanged(nameof(PublishCommandLine));
        OnPropertyChanged(nameof(PublishProblem));
        RunPublishCommand.NotifyCanExecuteChanged();
    }

    private bool CanPublish() => IsLoaded && PublishProblem.Length == 0;

    /// <summary>Runs dotnet publish in a Terminal tab with the options shown, whether or not they were applied to the project.</summary>
    [RelayCommand(CanExecute = nameof(CanPublish))]
    private Task RunPublishAsync()
    {
        if (SelectedProject is not { } project) return Task.CompletedTask;
        return _host.RunDotNetInTerminalAsync("Publish " + project.Name, ProjectDirectory, PublishCommand.Arguments(project.ProjectPath, PublishOptions));
    }

    [RelayCommand]
    private void CopyPublishLine() => _host.ReportStatus(_clipboard.TrySetText(PublishCommandLine) ? "Publish command copied" : "The clipboard is in use by another application; try again");

    [RelayCommand]
    private async Task EditProjectFileAsync()
    {
        if (SelectedProject is not { } project) return;
        if (!await CloseAsync()) return;
        await _host.EditProjectFileAsync(project.ProjectPath);
    }

    // ------------------------------------------------------------------ Apply and close

    private bool CanApply() => HasChanges && ErrorCount == 0 && !_applying;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private Task ApplyAsync() => _host.GuardAsync(async () =>
    {
        if (_document is not { } document || SelectedProject is not { } project) return;
        _applying = true;
        ApplyCommand.NotifyCanExecuteChanged();
        try
        {
            await ApplyCoreAsync(document, project);
        }
        finally
        {
            _applying = false;
            ApplyCommand.NotifyCanExecuteChanged();
        }
    });

    private async Task ApplyCoreAsync(ProjectPropertyDocument document, WorkspaceProject project)
    {
        var path = project.ProjectPath;
        var changes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in _rows.Where(row => row.IsChanged))
        {
            if (row.Name == ProjectPropertyCatalog.FrameworksRow) foreach (var (name, value) in ProjectPropertyCatalog.FrameworkChanges(row.NewValue)) changes[name] = value;
            else changes[row.Name] = row.NewValue.Length == 0 ? null : row.NewValue;
        }
        var fileChanges = new List<FileChange>();
        string? projectAfter = null, launchAfter = null;
        IReadOnlyList<LaunchProfileEdit> edits = [];
        if (changes.Count > 0)
        {
            projectAfter = document.With(changes);
            if (ProjectPropertyDocument.Verify(document.Text, projectAfter, changes) is { } problem)
                throw new InvalidOperationException("The project file change was not made, because " + char.ToLowerInvariant(problem[0]) + problem[1..]);
            if (projectAfter != document.Text) fileChanges.Add(new(path, document.Text, projectAfter, $"{changes.Count} propert{(changes.Count == 1 ? "y" : "ies")}"));
            else projectAfter = null;
        }
        if (_launchDirty && _launch != null)
        {
            // The default profile goes first; the others keep their order.
            edits = [.. Profiles.Select(profile => new LaunchProfileEdit(profile.OriginalName, profile.ToData(), profile.CopyOf))];
            launchAfter = _launch.With(edits);
            if (launchAfter != _launchText) fileChanges.Add(new(LaunchSettingsPath, _launchText, launchAfter, "Launch profiles"));
            else launchAfter = null;
        }
        if (fileChanges.Count == 0)
        {
            Status = "Nothing changes in the files: the values are what they already declare.";
            return;
        }
        void RefuseUnsavedEdits()
        {
            foreach (var change in fileChanges)
                if (_host.HasUnsavedEdits(change.Path)) throw new InvalidOperationException($"{Path.GetFileName(change.Path)} is open with unsaved edits. Save or undo them first, then apply again.");
        }
        RefuseUnsavedEdits();
        var warnings = string.Join(Environment.NewLine, Warnings(changes));
        if (!await _host.ReviewProjectChangesAsync($"Apply {project.Name} properties", fileChanges, warnings))
        {
            Status = "Not applied";
            return;
        }
        // The file may have been edited in its tab while the review was open.
        RefuseUnsavedEdits();

        var written = new List<string>();
        try
        {
            if (projectAfter != null)
            {
                await VerifiedFileWriter.WriteAsync(path, document.Text, projectAfter, text => ProjectPropertyDocument.Verify(document.Text, text, changes), _host.Lifetime);
                written.Add(path);
            }
            if (launchAfter != null)
            {
                try
                {
                    await VerifiedFileWriter.WriteAsync(LaunchSettingsPath, _launchText, launchAfter, text => LaunchSettingsDocument.Verify(text, edits), _host.Lifetime);
                }
                catch (Exception exception) when (projectAfter != null && exception is not OperationCanceledException)
                {
                    // Half an apply is not kept: the project file goes back as it was, so the page can keep everything typed and be applied again.
                    var originalText = document.Text;
                    try
                    {
                        await VerifiedFileWriter.WriteAsync(path, projectAfter, originalText, text => text == originalText ? null : "it does not read back as it was", CancellationToken.None);
                        written.Clear();
                    }
                    catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        throw new InvalidOperationException($"{exception.Message} The project file was changed and could not be put back ({rollback.Message}).", exception);
                    }
                    throw new InvalidOperationException($"{exception.Message} The project file was put back as it was, so nothing was applied; the changes are still on this page.", exception);
                }
                written.Add(LaunchSettingsPath);
            }
        }
        finally
        {
            // A project file that could not be put back after the launch file failed stays written; the rest of the shell hears about it.
            // Unless every file was written the page keeps the user's values, so they can be corrected and applied again.
            if (written.Count > 0)
            {
                await _host.ProjectFilesWrittenAsync(path, written, written.Contains(LaunchSettingsPath));
                if (written.Count == fileChanges.Count && ReferenceEquals(SelectedProject, project)) await LoadAsync();
            }
        }
        Status = written.Count == 2 ? "Applied to the project file and launchSettings.json" : written.Contains(path) ? "Applied to the project file" : "Launch profiles applied";
        _host.ReportStatus($"{project.Name}: {Status.ToLowerInvariant()}");
    }

    /// <summary>What the review should point out about the change: consequences that are easy to miss.</summary>
    private IEnumerable<string> Warnings(IReadOnlyDictionary<string, string?> changes)
    {
        if (changes.ContainsKey("TargetFramework") || changes.ContainsKey("TargetFrameworks") || changes.ContainsKey("TargetFrameworkVersion"))
            yield return "A new target framework needs a package restore; the project model reloads after the change.";
        if (_rows.Any(row => row.IsChanged && row.Source == PropertySource.Inherited))
            yield return "Values set in Directory.Build.props are overridden for this project only; the file itself is not changed.";
        if (changes.ContainsKey("AssemblyName") || changes.ContainsKey("RootNamespace"))
            yield return "Pack URIs and resource names that use the old assembly name or namespace are not updated.";
    }

    [RelayCommand]
    private Task CloseOverlayAsync() => CloseAsync();

    /// <summary>Closes the overlay, asking first when changes would be lost. False when the user kept it open.</summary>
    public async Task<bool> CloseAsync()
    {
        if (HasChanges && !await _host.Dialogs.ConfirmAsync("Discard changes", "Close project properties without applying the changes?")) return false;
        _loadCancel?.Cancel();
        IsOpen = false;
        Clear();
        _revertingSelection = true;
        SelectedProject = null;
        _revertingSelection = false;
        return true;
    }
}
