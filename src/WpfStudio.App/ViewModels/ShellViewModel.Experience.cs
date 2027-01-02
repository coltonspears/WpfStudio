using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Workbench;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Shell experience: theme selection, workspace summary, related-file context, the unified
/// command palette and start-page state. Presentation-neutral; views bind to these members.
/// </summary>
public sealed partial class ShellViewModel
{
    private static readonly StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

    [ObservableProperty] public partial bool IsSearchFocusRequested { get; set; }

    private void InitializeExperience()
    {
        InitializeImages();
        Documents.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasDocuments));
        InitializeSplitDesigner();
        InitializeSnippets();
    }

    // ------------------------------------------------------------------ Theme
    public bool IsLightTheme => ThemeName.Equals("Light", IgnoreCase);

    /// <summary>
    /// Whether WpfStudio's own dark theme is on. With a theme of an extension neither this nor <see cref="IsLightTheme"/> is true.
    /// </summary>
    public bool IsDarkTheme => ThemeName.Equals("Dark", IgnoreCase);
    partial void OnThemeNameChanged(string value) => Theme.Apply(value);
    [RelayCommand]
    private void SetTheme(string? name)
    {
        var isKnown = name is "Dark" or "Light" || Theme.Offered.Any(theme => theme.Name.Equals(name, IgnoreCase));
        if (!isKnown || name is null || name.Equals(ThemeName, IgnoreCase))
        {
            return;
        }

        ThemeName = name;
    }

    // ------------------------------------------------------------------ Workspace summary
    public string WorkspaceName => Workspace == null ? "" : Path.GetFileNameWithoutExtension(Workspace.Path);
    public string ProjectsSummary => Workspace == null ? "" : LoadedProjects.Summary(Workspace);
    public string WorkspaceSummary => Workspace == null ? "" : $"{LoadedProjects.Summary(Workspace)} · .NET SDK {Workspace.SdkVersion}";
    public string CommandCenterText => Workspace == null ? "Search files and commands" : WorkspaceName;
    /// <summary>A file is open in any tab, as text or as an image.</summary>
    public bool HasDocuments => Documents.Count > 0 || Images.Items.Count > 0;
    private void NotifyWorkspaceSummary()
    {
        OnPropertyChanged(nameof(WorkspaceName)); OnPropertyChanged(nameof(ProjectsSummary)); OnPropertyChanged(nameof(WorkspaceSummary)); OnPropertyChanged(nameof(CommandCenterText));
        RefreshAllRelated();
    }

    // ------------------------------------------------------------------ Start page
    public string? SamplePath { get; } = FindSample();
    public bool HasSample => SamplePath != null;
    [RelayCommand] private Task OpenSampleAsync() => SamplePath == null ? Task.CompletedTask : GuardAsync(() => OpenAndLoadBehindAsync(SamplePath));
    private static string? FindSample()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "CounterApp", "CounterApp.csproj");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
    [RelayCommand] private void FindInWorkspace() { ToolRequested?.Invoke(Workbenches.Search); IsSearchFocusRequested = true; }
    [RelayCommand] private Task OpenDataFolderAsync() => GuardAsync(() => { Directory.CreateDirectory(DataFolder); _desktop.Reveal(DataFolder); return Task.CompletedTask; });
    /// <summary>Opens the command palette on the snippets for the active editor's language.</summary>
    [RelayCommand] private void InsertSnippet()
    {
        if (ActiveDocument is not { IsReadOnly: false } document || !WpfStudio.Core.Text.SnippetCatalog.For(document.State.Extension).Any())
        { Status = "Snippets are available in C# and XAML editors"; return; }
        Palette.OpenCommands("> Snippet: ");
    }
    [RelayCommand] private void ShowShortcuts() => Palette.OpenCommands();

    // ------------------------------------------------------------------ Related files
    /// <summary>Conventional pairs, in the order <see cref="SwitchRelatedCommand"/> cycles through them.</summary>
    private List<string> ConventionalRelated(string path) =>
        RelatedFileLocator.Conventional(path, _allFiles.Concat(Documents.Select(d => d.State.Path)), candidate => File.Exists(candidate) || _store.Find(candidate) != null);
    /// <summary>Views and view models linked through a declared DataContext, found in the WPF index.</summary>
    private List<string> DataContextRelated(string path) => RelatedFileLocator.DataContext(path, WpfExplorer.Index, candidate => _store.Find(candidate)?.Content);
    private void RefreshRelated(EditorViewModel document)
    {
        var path = document.State.Path;
        document.Location = RelatedFileLocator.LocationFor(path, WorkspaceRoot);
        var related = ConventionalRelated(path).Concat(DataContextRelated(path)).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToList();
        if (document.RelatedFiles.Select(r => r.Path).SequenceEqual(related, StringComparer.OrdinalIgnoreCase)) return;
        document.RelatedFiles.Clear();
        foreach (var file in related) document.RelatedFiles.Add(new RelatedFile(RelatedFileLocator.RoleFor(path, file), file));
    }
    private void RefreshAllRelated() { foreach (var document in Documents) RefreshRelated(document); Images.RefreshLocations(); }
    private string WorkspaceRoot => Workspace == null ? "" : Path.GetDirectoryName(Path.GetFullPath(Workspace.Path)) ?? "";
    private string RelativeDirectory(string path) => RelatedFileLocator.RelativeDirectory(path, WorkspaceRoot);

    // ------------------------------------------------------------------ Command palette entries
    private PaletteEntry FileEntry(string path) => new(Path.GetFileName(path), RelativeDirectory(path), () => { RecordNavigationOrigin(); return OpenDocumentAsync(path); }, IconKind: FileIconKindConverter.KindFor(path));

    private PaletteEntry Command(string category, string label, ICommand command, object? parameter = null, string shortcut = "", string icon = "", string detail = "")
        => new(label, detail, async () =>
        {
            if (!command.CanExecute(parameter)) { Status = label + " isn't available right now"; return; }
            if (command is IAsyncRelayCommand asyncCommand) await asyncCommand.ExecuteAsync(parameter);
            else command.Execute(parameter);
        }, category, shortcut, icon.Length > 0 ? icon : IconOf(category));

    /// <summary>What a command without an icon of its own shows, so the names in the list line up with something.</summary>
    private static string IconOf(string category) => category switch
    {
        "Agents" => "Chat",
        "Build" => "Build",
        "Code" => "Braces",
        "Debug" => "Bug",
        "Edit" => "Text",
        "File" => "File",
        "Git" => "Git",
        "Help" => "Info",
        "Tests" => "Flask",
        "View" => "Eye",
        "Window" => "Window",
        "WPF" or "XAML" => "Markup",
        _ => "Command"
    };

    /// <summary>A memory-profiler command: shows the profiler first so the result is visible.</summary>
    private PaletteEntry MemoryCommand(string label, ICommand command, object? parameter = null, string icon = "", string detail = "")
        => new(label, detail, async () =>
        {
            ShowToolCommand.Execute(Workbenches.Profiler);
            if (!command.CanExecute(parameter)) { Status = label + " isn't available right now"; return; }
            if (command is IAsyncRelayCommand asyncCommand) await asyncCommand.ExecuteAsync(parameter);
            else command.Execute(parameter);
        }, "Memory", "", icon);

    /// <summary>Every shell command, grouped the same way as the menus.</summary>
    private IEnumerable<PaletteEntry> CommandEntries()
    {
        yield return Command("File", "Open solution or project…", OpenWorkspaceCommand, shortcut: "Ctrl+Shift+O", icon: "FolderOpen");
        yield return Command("File", "Clone repository…", CloneRepositoryCommand, icon: "Git", detail: "From GitHub, Azure DevOps or any Git server, then open its solution");
        foreach (var entry in SolutionSwitcherCommands()) yield return entry;
        yield return Command("File", "Open file…", OpenFileCommand, shortcut: "Ctrl+O", icon: "File");
        if (HasSample) yield return Command("File", "Open the CounterApp sample", OpenSampleCommand, icon: "Sample");
        yield return Command("File", "Save", SaveCommand, shortcut: "Ctrl+S", icon: "Save");
        yield return Command("File", "Save all", SaveAllCommand, shortcut: "Ctrl+Shift+S", icon: "Save");
        yield return Command("File", "Save without formatting", SaveAsIsCommand, shortcut: "Ctrl+K, Ctrl+Shift+S", icon: "Save", detail: "Leaves out format on save, clean-up and the whitespace rules this once");
        yield return Command("File", "Reload document from disk", ReloadDocumentCommand, icon: "Refresh");
        yield return Command("File", "Compare with file…", CompareWithFileCommand, icon: "Diff", detail: "The active file against an open tab or any file on disk");
        yield return Command("File", "Compare with clipboard", CompareWithClipboardCommand, icon: "Diff", detail: "The clipboard's text against the active file");
        yield return Command("File", "Compare with saved version", CompareWithSavedVersionCommand, icon: "Diff", detail: "Your unsaved edits against the file on disk");
        yield return Command("File", "Compare two files…", CompareTwoFilesCommand, icon: "Diff");
        foreach (var entry in CompareCommands()) yield return entry;
        yield return Command("File", "Local history for this file", LocalHistoryForFileCommand, shortcut: "Alt+Shift+H", icon: "Clock", detail: "Every version kept of the active file: compare and restore");
        yield return Command("File", "Local history for the workspace", LocalHistoryForWorkspaceCommand, icon: "Clock", detail: "Recent versions of every file, deleted files included");
        yield return Command("File", "Put label on local history…", PutLocalHistoryLabelCommand, icon: "Tag", detail: "Name this moment, to see what changed since");
        yield return Command("File", "Close document", CloseActiveCommand, shortcut: "Ctrl+W");
        foreach (var entry in SessionCommands()) yield return entry;
        yield return Command("Edit", "Find in workspace…", FindInWorkspaceCommand, icon: "Search");
        yield return Command("Edit", "Structural search and replace…", OpenStructuralSearchCommand, icon: "Braces", detail: "Find C# by its shape, such as $x$ == null, and rewrite every match");
        foreach (var entry in EditorEssentialCommands()) yield return entry;
        yield return Command("Edit", "Undo last workspace edit", UndoWorkspaceEditCommand);
        foreach (var entry in ClipboardHistoryCommands()) yield return entry;
        foreach (var entry in CopyReferenceCommands()) yield return entry;
        yield return Command("Code", "Go to definition", GoToDefinitionCommand, shortcut: "F12", icon: "Target");
        yield return Command("Code", "Go to type definition", GoToTypeDefinitionCommand, icon: "Target", detail: "The type of the variable or member at the caret; of a list or a task, what is in it");
        yield return Command("Code", "Go to implementation", GoToImplementationCommand, shortcut: "Ctrl+F12", icon: "Target", detail: "Implementations, overrides or derived types");
        foreach (var entry in NavigationBarCommands()) yield return entry;
        yield return Command("Code", "Find references", FindReferencesCommand, shortcut: "Shift+F12", icon: "Search");
        foreach (var entry in TypeHierarchyCommands()) yield return entry;
        yield return Command("Code", "Go to symbol…", GoToSymbolCommand, shortcut: "Ctrl+T", icon: "Braces", detail: "Search types and members across the solution");
        yield return Command("Code", "File structure…", ShowFileStructureCommand, shortcut: "Alt+\\", icon: "Braces", detail: "Types and members of this file, or the named elements and resources of XAML");
        yield return Command("Code", "Code metrics…", ShowCodeMetricsCommand, icon: "Gauge", detail: "Maintainability, complexity, coupling and lines per type and member, and the complex code that changes most");
        yield return Command("Code", "Recent files…", ShowRecentFilesCommand, shortcut: "Ctrl+E", icon: "Clock", detail: "The files you were in, the latest first");
        yield return Command("Code", "Go to last edit", LastEditCommand, shortcut: "Ctrl+Shift+Backspace", icon: "ArrowLeft", detail: "Again for the edit before it");
        yield return Command("Code", "Service registrations…", DiRegistrations.OpenCommand, icon: "Plug", detail: "Dependency-injection registrations, what asks for them, and missing or captive services");
        yield return Command("Code", "Next problem in file", NextIssueCommand, shortcut: "Alt+PgDn", icon: "Warning");
        yield return Command("Code", "Previous problem in file", PreviousIssueCommand, shortcut: "Alt+PgUp", icon: "Warning");
        yield return Command("Code", "Next error in workspace", NextErrorCommand, shortcut: "Alt+F8", icon: "Error", detail: "Goes through the errors of every file");
        yield return Command("Code", "Previous error in workspace", PreviousErrorCommand, shortcut: "Shift+Alt+F8", icon: "Error");
        yield return Command("Code", "Next member", NextMemberCommand, shortcut: "Ctrl+Alt+PgDn", icon: "ArrowDown", detail: "The next type, member or named element of this file");
        yield return Command("Code", "Previous member", PreviousMemberCommand, shortcut: "Ctrl+Alt+PgUp", icon: "ArrowUp");
        yield return Command("Code", "Next change since the last commit", NextChangeCommand, shortcut: "Ctrl+Shift+Alt+PgDn", icon: "Git");
        yield return Command("Code", "Previous change since the last commit", PreviousChangeCommand, shortcut: "Ctrl+Shift+Alt+PgUp", icon: "Git");
        yield return Command("Code", "Suppress the selected problem in source", SuppressInSourceCommand, icon: "Warning", detail: "#pragma warning lines around the problem selected in Problems");
        yield return Command("Code", "Suppress the selected problem in the suppression file", SuppressInSuppressionFileCommand, icon: "Warning", detail: "A SuppressMessage attribute in the project's GlobalSuppressions.cs");
        foreach (var severity in WpfStudio.Core.EditorConfig.EditorConfigSeverityWriter.Severities)
            yield return Command("Code", "Set the selected problem's rule to " + severity, SetRuleSeverityCommand, severity, icon: "Settings", detail: "In the nearest .editorconfig");
        yield return Command("Code", "Open copied stack trace", OpenStackTraceCommand, icon: "Bug", detail: "Finds the source lines of a stack trace on the clipboard");
        yield return Command("Edit", "Extend selection", ExtendSelectionCommand, shortcut: "Shift+Alt+=", detail: "Name, expression, statement, block and on");
        yield return Command("Edit", "Shrink selection", ShrinkSelectionCommand, shortcut: "Shift+Alt+-");
        yield return Command("Edit", "Add next occurrence", AddNextOccurrenceCommand, shortcut: "Shift+Alt+.", detail: "Selects the word at the caret, then each next place it occurs, with a caret in each");
        yield return Command("Edit", "Select every occurrence", SelectAllOccurrencesCommand, shortcut: "Shift+Alt+;", detail: "A caret at every occurrence of the selection, or of the word at the caret");
        yield return Command("Edit", "Remove the caret added last", RemoveLastCaretCommand, shortcut: "Shift+Alt+,");
        yield return Command("Edit", "Add a caret on the line above", AddCaretAboveCommand, shortcut: "Ctrl+Alt+Up", detail: "Ctrl+Alt+Click adds or removes a caret anywhere");
        yield return Command("Edit", "Add a caret on the line below", AddCaretBelowCommand, shortcut: "Ctrl+Alt+Down");
        yield return Command("Edit", "Back to one caret", SingleCaretCommand, shortcut: "Esc");
        foreach (var entry in TextCommands()) yield return entry;
        yield return Command("Code", "Navigate back", NavigateBackCommand, shortcut: "Ctrl+-", icon: "ArrowLeft");
        yield return Command("Code", "Navigate forward", NavigateForwardCommand, shortcut: "Ctrl+Shift+-", icon: "ArrowRight");
        yield return Command("Code", "Safe delete…", SafeDeleteCommand, shortcut: "Alt+Delete", detail: "Delete the type or member at the caret when nothing in C# or XAML uses it, and list the uses otherwise");
        yield return Command("Code", "Rename symbol…", RenameSymbolCommand, shortcut: "F2");
        yield return Command("Code", "Change signature…", ChangeSignatureCommand, shortcut: "Ctrl+F6", detail: "Reorder, rename, remove or add parameters, and fix every call");
        yield return Command("Code", "Use expression body", BodyRefactoringCommand, WpfStudio.Contracts.BodyRefactoringKinds.ExpressionBody, detail: "Turn the member or accessor at the caret into => form");
        yield return Command("Code", "Use block body", BodyRefactoringCommand, WpfStudio.Contracts.BodyRefactoringKinds.BlockBody, detail: "Turn the => member or accessor at the caret into a { } body");
        yield return Command("Code", "Introduce parameter…", BodyRefactoringCommand, WpfStudio.Contracts.BodyRefactoringKinds.IntroduceParameter, detail: "Make the selected expression a parameter that every call passes");
        yield return Command("Code", "Invert if", BodyRefactoringCommand, WpfStudio.Contracts.BodyRefactoringKinds.InvertIf, detail: "Negate the condition of the if at the caret and swap its branches");
        yield return Command("Code", "Format document", FormatCommand, icon: "Braces");
        yield return Command("Code", "Format selection", FormatSelectionCommand, shortcut: "Ctrl+K, Ctrl+F", icon: "Braces");
        yield return Command("Code", "Move type to its own file", MoveTypeToFileCommand, detail: "The type at the caret goes to a file named after it, through the change review");
        yield return Command("Code", "Rename file to match type", RenameFileToTypeCommand, detail: "Names the file after the one type it declares, through the change review");
        yield return Command("Code", "Sync namespaces with folders…", SyncNamespacesCommand, icon: "Folder", detail: "Root namespace of the project + folder path, with every use in C# and XAML");
        yield return Command("Code", "Code cleanup", CleanupActiveDocumentCommand, shortcut: "Ctrl+K, Ctrl+E", icon: "Braces", detail: "The cleanup profile from Settings, on this document");
        yield return Command("Code", "Code cleanup of this project…", CleanupProjectCommand, icon: "Braces", detail: "Every C# file of the active document's project, through the change review");
        yield return Command("WPF", "Find XAML text to move to resources…", FindXamlTextForResourcesCommand, icon: "Globe", detail: "The text a person reads in a XAML file or project, moved to a .resx in one reviewed change");
        yield return Command("Code", "Code cleanup of the whole solution…", CleanupSolutionCommand, icon: "Braces", detail: "Every C# file of the solution, through the change review");
        yield return Command("Code", "Cancel code cleanup", CancelCleanupCommand, icon: "Stop");
        yield return Command("Code", "Find unused code…", FindUnusedCodeCommand, icon: "Search", detail: "Types and members nothing in the solution's C# or XAML uses");
        yield return Command("Code", "Add .editorconfig…", AddEditorConfigCommand, detail: "From the editor settings and how the solution's files are laid out");
        yield return Command("Code", "Organize usings", RefactorCommand, "OrganizeUsings", detail: "Preview import changes");
        yield return Command("Code", "Generate constructor…", GenerateMembersCommand, "Constructor", icon: "Braces", detail: "From the fields and properties you choose");
        yield return Command("Code", "Generate Equals and GetHashCode…", GenerateMembersCommand, "Equality", icon: "Braces", detail: "Value equality over the members you choose, optionally IEquatable and ==");
        yield return Command("Code", "Generate overrides…", GenerateMembersCommand, "Overrides", icon: "Braces", detail: "Of the virtual and abstract members of the base types");
        yield return Command("Code", "Extract interface…", GenerateMembersCommand, "ExtractInterface", icon: "Braces", detail: "From the public members you choose; the type implements it");
        yield return Command("Code", "Pull members up…", GenerateMembersCommand, "PullUp", icon: "Braces", detail: "To a base class or interface declared in the solution");
        yield return Command("Code", "Use var", RefactorCommand, "UseVar");
        yield return Command("Code", "Use explicit type", RefactorCommand, "UseExplicitType");
        yield return Command("Code", "Move string to resource…", MoveToResourceCommand, icon: "Globe", detail: "Put the string at the caret in a .resx and use the generated property");
        foreach (var entry in XamlAbbreviationCommands()) yield return entry;
        yield return Command("WPF", "New WPF item…", NewWpfItemCommand, shortcut: "Ctrl+Shift+N", icon: "NewFile", detail: "View + view model, control, dictionary or converter");
        yield return Command("WPF", "Switch view ⇄ view model", SwitchRelatedCommand, shortcut: "F7", icon: "Swap");
        yield return Command("WPF", "Edit a copy of the template…", EditTemplateCopyCommand, icon: "Layers", detail: "Copy the default template of the WPF control at the caret into resources");
        yield return Command("WPF", "Edit binding…", EditBindingCommand, icon: "Link", detail: "Build the binding of the attribute at the caret by picking source, path, mode and converter");
        yield return Command("WPF", "Edit a copy of the style…", EditStyleCopyCommand, icon: "Layers", detail: "Copy the default style of the WPF control at the caret into resources");
        yield return Command("WPF", "Insert observable property…", InsertPropertyCommand, icon: "Plus");
        yield return Command("WPF", "Element properties…", OpenXamlPropertyGridCommand, shortcut: "F4", icon: "SymbolProperty", detail: "Edit the XAML element at the caret with an editor for each property");
        yield return Command("WPF", "Insert relay command…", InsertCommandCommand, icon: "Plus");
        yield return Command("WPF", "Extract to UserControl…", ExtractUserControlCommand, icon: "Layers", detail: "Move the element at the caret into a new UserControl");
        yield return Command("Edit", "Insert snippet…", InsertSnippetCommand, icon: "Braces", detail: "MVVM, WPF and C# templates; or type a shortcut and press Tab");
        yield return Command("Edit", "Surround with…", SurroundWithCommand, shortcut: "Alt+Shift+S", icon: "Braces", detail: "Wrap the selected lines in if, try, using, a loop, #region or a snippet of your own; XAML elements in a Border, Grid or panel");
        yield return Command("Edit", "Reload snippets", ReloadSnippetsCommand, icon: "Refresh", detail: "Read .wpfstudio/snippets and your own snippets folder again");
        yield return Command("Edit", "Open your snippets folder", OpenSnippetsFolderCommand, icon: "FolderOpen", detail: "Visual Studio .snippet files and .json snippets for you alone");
        foreach (var entry in SurroundEntries()) yield return entry;
        if (ActiveDocument is { IsReadOnly: false } editor)
            foreach (var snippet in WpfStudio.Core.Text.SnippetCatalog.For(editor.State.Extension))
                yield return new PaletteEntry("Snippet: " + snippet.Title, SnippetDetail(snippet),
                    () => { if (Documents.Contains(editor)) { ActiveDocument = editor; editor.InsertSnippet(snippet); } return Task.CompletedTask; }, "Snippets", Icon: "Braces");
        yield return Command("WPF", "Rename resource key…", RenameResourceCommand, icon: "Tag");
        yield return Command("WPF", "Edit grid rows and columns…", OpenGridEditorCommand, icon: "Grid", detail: "Insert, move, resize and delete the rows and columns of the Grid at the caret; its children keep their cells");
        yield return Command("WPF", "Find repeated XAML values…", FindRepeatedXamlValuesCommand, icon: "Search");
        yield return Command("WPF", "Keyboard map of this app…", OpenAppKeysCommand, icon: "Keyboard");
        yield return Command("WPF", "Refresh WPF index", RefreshWpfCommand, icon: "Refresh");
        yield return Command("WPF", "Insert control…", InsertControlCommand, icon: "Plus", detail: "A WPF control, a control of this project or a layout pattern, at the caret of a XAML file");
        yield return Command("WPF", "Import asset…", ImportAssetCommand, icon: "Image");
        yield return Command("WPF", "Import SVG as XAML…", ImportSvgCommand, icon: "Image", detail: "A DrawingImage, a Viewbox of paths or path data from an .svg file or the clipboard");
        yield return Command("WPF", "Show pack URI", ShowPackUriCommand, icon: "Link");
        yield return Command("WPF", "Pick colour…", PickXamlColourCommand, icon: "Eye", detail: "Change the colour value at the caret in a XAML file");
        // The solution's commands keep their short names, which rank first for "build"; the detail says what they cover.
        var solutionScope = IsPartiallyLoaded ? "The loaded projects of the solution" : "The whole solution";
        yield return Command("Build", "Build", BuildCommand, shortcut: "Ctrl+Shift+B", icon: "Build", detail: solutionScope);
        yield return Command("Build", "Rebuild", RebuildCommand, detail: solutionScope);
        yield return Command("Build", "Clean", CleanCommand, icon: "Trash", detail: solutionScope);
        yield return Command("Build", "Build project", BuildCurrentProjectCommand, shortcut: "Ctrl+B", icon: "Build", detail: CurrentProject is { } current ? current.Name + " and the projects it references" : "The project of the file you are editing");
        yield return Command("Build", "Rebuild project", RebuildCurrentProjectCommand, detail: CurrentProject?.Name ?? "");
        yield return Command("Build", "Clean project", CleanCurrentProjectCommand, icon: "Trash", detail: CurrentProject?.Name ?? "");
        yield return Command("Build", "Build startup project", BuildStartupProjectCommand, icon: "Build", detail: StartupProject is { } startup ? startup.Name + " and the projects it references" : "");
        yield return Command("Debug", "Choose startup projects…", ChooseStartupProjectsCommand, icon: "Play", detail: _launchSets?.Chosen is { } launchSet ? "Run and Debug start " + launchSet.Name : "Start several projects together");
        if (CanChooseProjects)
        {
            yield return Command("Build", "Choose projects to load…", ChooseProjectsToLoadCommand, icon: "Folder", detail: Workspace is { } loaded ? LoadedProjects.Summary(loaded) : "");
            yield return Command("Build", "Load all projects", LoadAllProjectsCommand, icon: "Folder");
            yield return Command("File", "Save as solution filter…", SaveSolutionFilterCommand, icon: "Save", detail: "A .slnf of the loaded projects, for Visual Studio or to open here");
        }
        yield return Command("Build", "Build with timing report", BuildWithTimingReportCommand, icon: "Gauge", detail: "Build, then see which projects, targets and tasks took the time");
        yield return Command("Build", "Rebuild with timing report", RebuildWithTimingReportCommand, icon: "Gauge", detail: "Rebuild, then see which projects, targets and tasks took the time");
        yield return Command("Build", "Show last timing report", ShowTimingReportCommand, icon: "Gauge", detail: "The last timed build of this workspace, and the ones before it");
        yield return Command("Build", "Restore packages", RestoreCommand, icon: "Package");
        yield return Command("Tests", "Run affected tests", Tests.RunAffectedCommand, shortcut: "Ctrl+Alt+T", icon: "Diff", detail: "Only the tests your changes can affect, worked out from what they use");
        yield return Command("Tests", "Record UI test…", OpenUiTestRecordCommand, icon: "Record", detail: "Record clicks, typing and choices in the app running with inspection, then write them as a test");
        yield return Command("Tests", "Run tests until they fail", RunTestsUntilFailureCommand, icon: "Continue", detail: "The selected tests, or the playlist shown, again and again until a run fails");
        yield return Command("Tests", "Check for flaky tests", CheckForFlakyTestsCommand, icon: "Timeline", detail: "Run the selected tests, or the playlist shown, many times and list each test that did not pass every time");
        yield return Command("Tests", "Choose a test playlist…", Tests.ChoosePlaylistCommand, icon: "List", detail: "Show only the tests of a Visual Studio .playlist file, or open one from anywhere");
        yield return Command("Build", "Cancel running operation", CancelOperationCommand, icon: "Stop");
        yield return Command("Build", "Project properties…", OpenSelectedProjectPropertiesCommand, shortcut: "Alt+Enter", icon: "Settings", detail: "Target framework, build options, versions, publish options and launch profiles");
        yield return Command("Build", "Publish…", OpenPublishCommand, icon: "Export", detail: "Publish a project to a folder: profiles, runtime, single file, ReadyToRun");
        yield return Command("Debug", "Start debugging", DebugCommand, shortcut: "F5", icon: "Play");
        yield return Command("Debug", "Run without debugging", RunCommand, shortcut: "Ctrl+F5", icon: "PlayOutline");
        yield return Command("Debug", "Stop debugging", Debugger.StopCommand, shortcut: "Shift+F5", icon: "Stop");
        yield return Command("Debug", "Restart debugging", RestartDebuggingCommand, shortcut: "Ctrl+Shift+F5", icon: "Restart", detail: "Stop, build and start the program again");
        yield return Command("Debug", "Run to cursor", RunToCursorCommand, shortcut: "Ctrl+F10", icon: "Play", detail: "Run to the caret line, starting debugging if needed");
        foreach (var entry in DebugInlineCommands()) yield return entry;
        yield return Command("Debug", "Run with Hot Reload", RunWithHotReloadCommand, shortcut: "Alt+F10", icon: "Refresh", detail: "dotnet watch applies saved C# edits to the running app; XAML edits need a restart");
        yield return Command("Debug", "Toggle breakpoint", Breakpoints.ToggleCommand, shortcut: "F9");
        yield return Command("Debug", "Breakpoint settings…", Breakpoints.EditSettingsCommand, icon: "Bug", detail: "Condition, hit count and tracepoint message of the caret line's breakpoint");
        yield return Command("Debug", "Breakpoint condition…", Breakpoints.ConditionCommand, icon: "Bug", detail: "Break only when a C# expression is true");
        yield return Command("Debug", "Breakpoint hit count…", Breakpoints.HitCountCommand, icon: "Bug", detail: "Break on a hit number, from a hit, or every Nth hit");
        yield return Command("Debug", "Tracepoint log message…", Breakpoints.LogMessageCommand, icon: "Bug", detail: "Log a message with {expressions} and continue");
        yield return Command("Debug", "Add watch", Breakpoints.AddWatchCommand, icon: "Eye", detail: "Watch the expression at the caret or the selection");
        yield return Command("Debug", "Pin value to line", Breakpoints.PinValueCommand, icon: "Pin", detail: "Keep the value of the expression at the caret on its line whenever the debugger stops there; again takes it off");
        yield return Command("Debug", "Remove all pinned values", Debugger.ClearPinnedCommand, icon: "Trash");
        yield return Command("Debug", "Break at function…", BreakAtFunctionCommand, icon: "Bug", detail: "Break whenever a method with a given name is called");
        yield return Command("Debug", "Delete all breakpoints", Breakpoints.DeleteAllCommand, shortcut: "Ctrl+Shift+F9", icon: "Trash", detail: "Every breakpoint of this workspace, after asking");
        yield return Command("Debug", "Enable all breakpoints", Debugger.EnableAllBreakpointsCommand, icon: "Bug");
        yield return Command("Debug", "Disable all breakpoints", Debugger.DisableAllBreakpointsCommand, icon: "Bug", detail: "They stay, with their conditions, but stop nothing");
        yield return Command("Debug", "Show breakpoints", Breakpoints.ShowCommand, icon: "Bug", detail: "Conditions, enabled state and binding status");
        yield return Command("Debug", "Threads and stacks…", ShowDebugThreadsCommand, icon: "Bug", detail: "Every thread of the paused program, its stack and what it is waiting for");
        yield return Command("Debug", "App logs…", OpenAppLogsCommand, icon: "Output", detail: "The log files your app writes, as entries to filter, search and follow");
        yield return Command("Debug", "Install or reinstall the debugger", Debugger.InstallAdapterCommand, icon: "Bug", detail: "Download netcoredbg into your WpfStudio profile");
        yield return Command("Debug", "Attach to process…", ShowToolCommand, Workbenches.Debugger, icon: "Plug");
        yield return Command("View", "Solution Explorer", ShowToolCommand, Workbenches.Explorer, icon: "Folder");
        yield return Command("View", "WPF Explorer", ShowToolCommand, Workbenches.WpfTools, icon: "Layers");
        yield return Command("View", "XAML Designer", OpenDesignerCommand, icon: "Layers");
        yield return Command("WPF", "Compare all view snapshots", CompareAllViewSnapshotsCommand, icon: "Diff", detail: "Render every view that has approved snapshots and list what changed");
        yield return Command("WPF", "Open view in its own window", OpenShowcaseCommand, icon: "Window", detail: "Use the active view live, take pictures of it, and make videos that show how it is used");
        yield return Command("WPF", "Preview variants", OpenPreviewVariantsCommand, icon: "Grid", detail: "See the active view in several cultures, themes, sizes and scales side by side");
        yield return Command("View", "Split XAML and preview", ToggleSplitCommand, shortcut: "Shift+F7", icon: "SplitView", detail: "Show the active XAML file's live preview beside its markup, or hide it");
        yield return Command("View", "Live XAML", ShowToolCommand, Workbenches.LiveInspection, icon: "Layers");
        yield return Command("Debug", "Capture live data as preview data…", LiveInspection.CaptureAsPreviewDataCommand, icon: "Layers", detail: "Snapshot the selected element's data in the running app and save it as the view's design data");
        yield return Command("Debug", "Run with XAML inspection", RunWithInspectionCommand, icon: "PlayOutline");
        yield return Command("Debug", "Debug with XAML inspection", DebugWithInspectionCommand, icon: "Play");
        yield return Command("Debug", "XAML Hot Reload", ToggleXamlHotReloadCommand, icon: "Refresh", detail: "Turn on or off: edits to XAML show in an app launched with inspection");
        yield return Command("View", "Agents", OpenAgentsCommand, icon: "Chat", detail: "Claude Code, Codex, Cursor and other coding agents, running in this window");
        yield return Command("View", "Output", ShowToolCommand, Workbenches.Output, icon: "Output");
        yield return Command("View", "Problems", ShowToolCommand, Workbenches.Problems, icon: "Warning");
        yield return Command("View", "Search results", ShowToolCommand, Workbenches.Search, icon: "Search");
        yield return Command("View", "Earlier search results", ShowEarlierResultsCommand, icon: "Clock", detail: "The list the Search pane showed before this one: matches, references or calls");
        if (ActiveDocument?.Preview is { } preview) yield return Command("View", "Toggle preview", preview.ToggleCommand, shortcut: "Ctrl+Shift+V", icon: "Eye", detail: "Between a Markdown page or a table and its text");
        if (Images.Active is { } picture) yield return Command("View", "Quick look", picture.ShowQuickLookCommand, icon: "Eye", detail: "The picture's colours, pack URI and the other pictures of its folder");
        yield return Command("View", "Terminal", ShowToolCommand, Workbenches.Terminal, shortcut: "Ctrl+`", icon: "Terminal");
        yield return Command("View", "Debugger", ShowToolCommand, Workbenches.Debugger, icon: "Bug");
        yield return Command("View", "SQL Server", ShowToolCommand, Workbenches.Database, icon: "Database");
        yield return Command("Tools", "Memory profiler", ShowToolCommand, Workbenches.Profiler, icon: "Layers", detail: "Dumps, live snapshots, GC roots and reference-removal estimates");
        yield return Command("Tools", "Performance profiler", ShowToolCommand, Workbenches.Performance, icon: "Gauge", detail: "Record a .NET process: flame graph, call tree, hot spots, thread timeline and findings");
        yield return Command("Tools", "Benchmarks", OpenBenchmarksCommand, icon: "Timeline", detail: "Run BenchmarkDotNet benchmarks and see which got slower or allocate more than before");
        yield return Command("Tools", "Run benchmark at caret", RunBenchmarkAtCaretCommand, icon: "Play", detail: "The [Benchmark] method around the caret, or every benchmark of its class");
        yield return Command("Tools", "Open performance trace…", OpenPerformanceTraceCommand, icon: "FolderOpen", detail: "A .nettrace or .etl file recorded here, by dotnet-trace, by PerfView or by an agent");
        foreach (var entry in ScratchpadCommands()) yield return entry;
        yield return Command("Tools", "API client", OpenApiClientCommand, icon: "Request", detail: "Send HTTP requests, import OpenAPI or Postman collections, generate C# models");
        yield return Command("Tools", "API load run", OpenApiLoadRunCommand, icon: "Gauge", detail: "Send a request or a collection from many users at once: response times, errors and a pass or fail verdict");
        yield return Command("Tools", "Check API against OpenAPI", OpenApiContractCommand, icon: "Target", detail: "Hold a collection's responses against its OpenAPI description: status, headers, content type and body, and the operations no request calls");
        yield return Command("Tools", "Generate C# models from JSON or OpenAPI", OpenModelGeneratorCommand, icon: "Braces", detail: "System.Text.Json or Newtonsoft.Json classes, with quicktype's options");
        yield return Command("Tools", "Regular expression workbench", OpenRegexWorkbenchCommand, icon: "Search", detail: "Matches and groups as you type, replace, split, the pattern explained, and the C# code");
        yield return Command("Tools", "Open the regular expression at the caret in the workbench", OpenRegexAtCaretCommand, icon: "Search", detail: "The C# string literal at the caret, with the RegexOptions written beside it");
        yield return Command("Tools", "Network and proxy settings", OpenSettingsCommand, NetworkPage, icon: "Globe", detail: "The proxy for the API client, the DevOps workbench and downloads");
        yield return Command("Tools", "Symbol directories settings", OpenSettingsCommand, SymbolsPage, icon: "FolderOpen", detail: "Folders the XAML designer searches for assemblies a project's build does not provide");
        yield return Command("Build", "Manage user secrets…", ManageUserSecretsCommand, icon: "Braces", detail: CurrentProject is { } secrets ? secrets.Name + ": secrets kept outside the repository" : "Secrets of the current project, kept outside the repository");
        yield return MemoryCommand("Capture memory snapshot", MemoryProfiler.CaptureCommand, icon: "Camera", detail: "Snapshot the selected process's managed heap");
        yield return MemoryCommand("Open memory dump…", MemoryProfiler.OpenDumpCommand, icon: "FolderOpen");
        yield return MemoryCommand("Compare memory snapshots", MemoryProfiler.ShowViewCommand, "4", icon: "Timeline", detail: "Live memory, snapshot history and type growth");
        yield return MemoryCommand("Set memory baseline", MemoryProfiler.SetBaselineCommand, icon: "Baseline");
        yield return MemoryCommand("Memory: go to type or address", MemoryProfiler.FocusGoToCommand, icon: "Search");
        yield return MemoryCommand("Export memory report…", MemoryProfiler.ExportReportCommand, icon: "Export", detail: "HTML report or JSON data");
        yield return Command("View", ShowInlayHints ? "Hide inline hints" : "Show inline hints", ToggleInlayHintsCommand, icon: "Text", detail: "Parameter names for literal arguments and types of var declarations");
        yield return Command("View", ShowCodeLens ? "Hide reference counts (CodeLens)" : "Show reference counts (CodeLens)", ToggleCodeLensCommand, icon: "Search", detail: "C# references and XAML bindings above each declaration");
        yield return Command("View", ShowInlineBlame ? "Hide Git history above members" : "Show Git history above members", ToggleInlineBlameCommand, icon: "Git", detail: "Who last changed each C# type and member, with the commits behind it");
        yield return Command("View", "Collapse to definitions", CollapseToDefinitionsCommand, shortcut: "Ctrl+M, Ctrl+O", icon: "Collapse", detail: "Fold the bodies of members, for an overview of what the file declares");
        yield return Command("View", "Collapse all regions", CollapseAllCommand, icon: "Collapse");
        yield return Command("Edit", "Convert line endings to CRLF", ConvertActiveLineEndingsCommand, "\r\n", detail: "Every line break in the active file, as one step that Undo reverses");
        yield return Command("Edit", "Convert line endings to LF", ConvertActiveLineEndingsCommand, "\n", detail: "Every line break in the active file, as one step that Undo reverses");
        yield return Command("View", "Expand all regions", ExpandAllCommand, icon: "Expand");
        yield return Command("View", "Dark theme", SetThemeCommand, "Dark", icon: "Moon");
        yield return Command("View", "Light theme", SetThemeCommand, "Light", icon: "Sun");
        foreach (var theme in Theme.Offered)
        {
            yield return Command("View", $"Theme: {theme.Name}", SetThemeCommand, theme.Name, icon: theme.IsLight ? "Sun" : "Moon", detail: "A color theme of an extension");
        }

        yield return Command("View", "Save window layout", SaveLayoutCommand, icon: "Sidebar");
        foreach (var entry in WindowLayoutCommands()) yield return entry;
        yield return Command("View", "Reset window layout", ResetLayoutCommand, icon: "Sidebar");
        yield return Command("Tools", "NuGet packages", OpenPackagesCommand, icon: "Package", detail: "Search, install, update, remove");
        yield return Command("Tools", "Extensions", ShowToolCommand, Workbenches.Extensions, icon: "Plug", detail: "Visual Studio extensions: browse, install, turn off");
        foreach (var entry in Features.Extensions.Added.Commands.PaletteEntries())
        {
            yield return entry;
        }

        yield return Command("Tools", "Project dependencies", OpenProjectDependenciesCommand, icon: "Nodes", detail: "What each project references, why, and what appears unused");
        yield return Command("Tools", "EF Core migrations", OpenEfMigrationsCommand, icon: "Database", detail: "List, add, remove, apply and script migrations through dotnet ef");
        if (Features.Git is { HasRemote: true } git)
        {
            yield return Command("Tools", git.RemoteText, git.OpenRemoteCommand, icon: "Link", detail: git.Remote!.WebUrl);
            yield return Command("Tools", git.PullRequestText, git.CreatePullRequestCommand, icon: "Link", detail: "Opens " + git.Remote.HostName + " for the current branch");
        }
        yield return Command("Tools", "Rebase commits", OpenRebasePlanCommand, icon: "Commit", detail: "Reorder, reword, squash or drop the branch's commits, previewed before anything is rewritten");
        yield return Command("Tools", "Git changes", OpenGitCommand, icon: "Git", detail: "Stage, commit, branches and history");
        yield return Command("Tools", "History of the selected lines", ShowLineHistoryCommand, icon: "Timeline", detail: "Every commit that changed them, wherever they stood in the file then");
        foreach (var entry in BranchStatusCommands()) yield return entry;
        foreach (var entry in BlameLineCommands()) yield return entry;
        var devOps = Features.DevOps;
        yield return Command("Tools", "DevOps: Pull requests", OpenDevOpsTabCommand, "0", icon: "PullRequest", detail: "Review, vote, comment, complete and check out pull requests on Azure DevOps or GitHub");
        yield return Command("Tools", "Git: worktrees", OpenGitWorktreesCommand, icon: "Git", detail: "Other folders checked out from this repository: create, open, lock, remove and prune");
        yield return Command("Tools", "Git: recover lost work", OpenGitRecoverCommand, icon: "Git", detail: "The reflog: commits lost to a reset, amend, rebase or deleted branch, dropped stashes, and Undo");
        yield return Command("Tools", "DevOps: " + devOps.WorkItemsTitle, OpenDevOpsTabCommand, "1", icon: "WorkItem", detail: "Assigned to me, the current iteration, saved queries; change state, comment, create a branch");
        yield return Command("Tools", "DevOps: " + devOps.PipelinesTitle, OpenDevOpsTabCommand, "2", icon: "Pipeline", detail: "Runs, stages, jobs and logs; run, cancel, retry and approve");
        yield return Command("Tools", "DevOps: Access and settings", OpenDevOpsTabCommand, "3", icon: "Plug", detail: "What the signed-in token can do, and the workbench's preferences");
        if (devOps.IsConnected)
            yield return Command("Tools", "DevOps: Create pull request", devOps.CreatePullRequestCommand, icon: "PullRequest", detail: "From " + Features.Git.Branch);
        yield return Command("Tools", "Settings", OpenSettingsCommand, shortcut: "Ctrl+,", icon: "Settings", detail: "Appearance, text editor, code intelligence, files, agents and shortcuts");
        yield return Command("Tools", "Import settings", ImportSettingsCommand, icon: "Settings", detail: "From a file that another computer or colleague exported");
        yield return Command("Tools", "Export settings", ExportSettingsCommand, icon: "Settings", detail: "To a file, without your solutions, folders and proxy");
        yield return Command("Tools", "Text editor settings", OpenSettingsCommand, EditorPage, icon: "Text", detail: "Font, tabs and indentation, display and editing");
        yield return Command("Tools", "Keyboard shortcuts", OpenSettingsCommand, ShortcutsPage, icon: "Keyboard", detail: "Every command with a shortcut, and change them");
        yield return Command("View", "Zoom in", Editor.ZoomInCommand, shortcut: "Ctrl+Mouse wheel", icon: "ZoomIn", detail: "A larger editor font");
        yield return Command("View", "Zoom out", Editor.ZoomOutCommand, icon: "ZoomOut", detail: "A smaller editor font");
        yield return Command("View", "Reset zoom", Editor.ResetZoomCommand, icon: "ActualSize", detail: "The default editor font size");
        yield return Command("View", "Full screen", ToggleFullScreenCommand, shortcut: "Shift+Alt+Enter", icon: "Expand", detail: "The window over the whole screen, taskbar included; again to go back");
        yield return Command("View", "Hide or show the tool panes", ToggleToolPanesCommand, shortcut: "Ctrl+Shift+F12", icon: "Sidebar", detail: "Leaves the whole window to the editor; again to bring the same panes back");
        yield return Command("View", "Enlarge or restore the tool pane", TogglePaneRoomCommand, shortcut: "Ctrl+Shift+'", icon: "Expand", detail: "Gives the pane in use most of the window; again to give it back");
        yield return Command("View", StickyScroll.IsEnabled ? "Hide sticky scroll" : "Show sticky scroll", StickyScroll.ToggleCommand, icon: "Pin", detail: "Pin the headers of the classes, members and XAML elements you are scrolling through");
        yield return Command("Tools", "Reload workspace", ReloadWorkspaceCommand, icon: "Refresh");
        foreach (var entry in ProjectViewCommands()) yield return entry;
        foreach (var entry in FileNestingCommands()) yield return entry;
        yield return Command("Tools", "Restart language service", RestartWorkspaceCommand, icon: "Restart");
        yield return Command("Help", "Open WpfStudio data folder", OpenDataFolderCommand, icon: "FolderOpen", detail: "Settings, layouts, logs and recovery files");
        foreach (var entry in WorkbenchCommands()) yield return entry;
    }
}
