using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.IO;
using WpfStudio.Core.Resx;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Features.Resources;

/// <summary>What .resx editing needs from the shell beyond the workbench: the documents, the project model and the change review.</summary>
public interface IResxEditingHost : IWorkbenchHost
{
    IUiDispatcher UiDispatcher { get; }
    DocumentStore DocumentStore { get; }
    IReadOnlyList<WorkspaceProject> LoadedProjects { get; }
    EditorViewModel? ActiveEditor { get; }
    /// <summary>Adds a tab for the document without switching to it.</summary>
    void ShowDocumentInBackground(DocumentState document);
    /// <summary>Saves the document through its tab, as Save does; false when it was not saved.</summary>
    Task<bool> SaveDocumentAsync(DocumentState document);
    /// <summary>Shows the changes in the change review and, when accepted, applies them to open documents. False when declined.</summary>
    Task<bool> ReviewAndApplyAsync(string title, IReadOnlyList<FileChange> changes, string warnings);
    /// <summary>Renames the C# symbol at <paramref name="offset"/> of the document through the language service, with its review.</summary>
    Task<bool> RenameCSharpSymbolAsync(DocumentState document, int offset, string newName);
    void Reveal(string path);
    void AppendOutput(string line);
    void ReportFault(Exception fault);
    /// <summary>The Move to resource form opened or closed.</summary>
    void OverlayChanged();
}

/// <summary>
/// The shell's .resx editing: gives each .resx tab its table, keeps generated classes in step with their .resx on save, creates
/// a class for a .resx that has none, and moves a string literal from C# or XAML into a .resx. It is the tables' host, so a
/// table reaches the shell only through it.
/// </summary>
public sealed class ResxEditingCoordinator : IResxTableHost
{
    private const string PreferenceFile = "resx-editor.json";
    private readonly IResxEditingHost _host;
    private readonly string _dataDirectory;
    private readonly List<EditorViewModel> _editors = [];
    // The text each open neutral .resx had on disk when it was opened or last saved: the class generated from it is the one this
    // editor may replace without asking, because it shows nobody changed the class by hand since.
    private readonly Dictionary<string, Task<string?>> _savedResx = new(StringComparer.OrdinalIgnoreCase);
    private bool _openAsTable = true;

    public ResxEditingCoordinator(IResxEditingHost host, IMessenger messenger, string dataDirectory)
    {
        _host = host;
        _dataDirectory = dataDirectory;
        MoveToResource.OpenChanged += host.OverlayChanged;
        messenger.Register<ResxEditingCoordinator, DocumentSavedMessage>(this, static (coordinator, message) => coordinator.OnSaved(message.Document));
        _host.DocumentsChanged += UpdateActivity;
        LoadPreferenceAsync().Forget(host.ReportFault);
    }

    /// <summary>The form of "Move to resource".</summary>
    public MoveToResourceViewModel MoveToResource { get; } = new();
    /// <summary>Whether a .resx opens in the table (the default) or as XML, as last chosen.</summary>
    public bool OpenAsTable => _openAsTable;

    // ------------------------------------------------------------------ Editors
    /// <summary>Gives a new editor its table when it is a .resx, and its Move to resource command.</summary>
    public void Attach(EditorViewModel editor)
    {
        editor.MoveToResourceHandler = MoveToResourceAsync;
        if (!editor.IsResx) return;
        var state = editor.State;
        if (ResxFamily.Split(state.Path).Culture.Length == 0 && !_savedResx.ContainsKey(state.Path))
            _savedResx[state.Path] = state.IsDirty ? Task.Run(() => ReadDiskAsync(state.Path, _host.Lifetime)) : Task.FromResult<string?>(state.Content);
        editor.ResxTable = new ResxTableViewModel(this, editor.State.Path);
        editor.ShowsResxTable = _openAsTable;
        editor.ResxViewChosen = table =>
        {
            SavePreference(table);
            UpdateActivity();
        };
        _editors.Add(editor);
        UpdateActivity();
    }

    public void Detach(EditorViewModel editor)
    {
        editor.MoveToResourceHandler = null;
        if (!_editors.Remove(editor)) return;
        editor.ResxTable?.Dispose();
        editor.ResxTable = null;
        if (!_editors.Any(other => other.State.Path.Equals(editor.State.Path, StringComparison.OrdinalIgnoreCase))) _savedResx.Remove(editor.State.Path);
    }

    // A table reads its files only while it is the one on screen; every other one just notes that it is behind.
    private void UpdateActivity()
    {
        var active = _host.ActiveEditor;
        foreach (var editor in _editors)
            if (editor.ResxTable is { } table) table.IsActive = editor.ShowsResxTable && (active is null || ReferenceEquals(active, editor));
    }

    private async Task LoadPreferenceAsync()
    {
        var path = Path.Combine(_dataDirectory, PreferenceFile);
        bool? table = await Task.Run(async () =>
        {
            try
            {
                return File.Exists(path) ? JsonSerializer.Deserialize<ResxPreference>(await File.ReadAllTextAsync(path))?.OpenAsTable : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        });
        if (table is { } value) await _host.UiDispatcher.InvokeAsync(() => _openAsTable = value);
    }

    private void SavePreference(bool table)
    {
        if (_openAsTable == table) return;
        _openAsTable = table;
        var path = Path.Combine(_dataDirectory, PreferenceFile);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new ResxPreference(table));
        Task.Run(() => AtomicFile.WriteAsync(path, bytes)).Forget(_host.ReportFault);
    }

    private sealed record ResxPreference(bool OpenAsTable);

    // ------------------------------------------------------------------ IResxTableHost
    IUiDispatcher IResxTableHost.Dispatcher => _host.UiDispatcher;
    IUserDialogService IResxTableHost.Dialogs => _host.Dialogs;
    DocumentState? IResxTableHost.FindDocument(string path) => _host.DocumentStore.Find(path);
    IReadOnlyList<string> IResxTableHost.OpenDocumentPaths => _host.OpenDocumentPaths;

    event Action? IResxTableHost.DocumentsChanged
    {
        add => _host.DocumentsChanged += value;
        remove => _host.DocumentsChanged -= value;
    }

    void IResxTableHost.ReportStatus(string status) => _host.ReportStatus(status);
    void IResxTableHost.ReportFault(Exception fault) => _host.ReportFault(fault);
    Task IResxTableHost.GuardAsync(Func<Task> action) => _host.GuardAsync(action);

    async Task<DocumentState> IResxTableHost.OpenForEditingAsync(string path)
    {
        var document = _host.DocumentStore.Find(path) ?? await _host.DocumentStore.OpenAsync(path, _host.Lifetime);
        _host.ShowDocumentInBackground(document);
        return document;
    }

    DocumentState IResxTableHost.CreateDocument(string path, string text)
    {
        var document = _host.DocumentStore.Create(path, text);
        _host.ShowDocumentInBackground(document);
        return document;
    }

    Task IResxTableHost.CreateClassAsync(string neutralPath, bool isPublic) => _host.GuardAsync(() => CreateClassAsync(neutralPath, isPublic));

    async Task IResxTableHost.RemoveLanguageAsync(ResxCultureFile file)
    {
        var name = Path.GetFileName(file.Path);
        bool onDisk = File.Exists(file.Path);
        var message = onDisk
            ? $"Remove {file.DisplayName}? WpfStudio does not delete files, so {name} stays on disk: its tab closes and File Explorer shows it for you to delete. The column goes when the file is gone."
            : $"Remove {file.DisplayName}? {name} was never saved, so closing its tab removes it.";
        if (!await _host.Dialogs.ConfirmAsync("Remove language", message)) return;
        if (_host.DocumentStore.Find(file.Path) is not null && !await _host.CloseDocumentAsync(file.Path)) return;
        if (onDisk)
        {
            _host.Reveal(file.Path);
            _host.ReportStatus($"{name} is shown in File Explorer. Delete it there to remove {file.DisplayName}.");
        }
        else _host.ReportStatus($"Removed {file.DisplayName}.");
    }

    async Task<bool> IResxTableHost.RenameGeneratedPropertyAsync(ResxClassInfo info, string property, string newName)
    {
        var designer = _host.DocumentStore.Find(info.DesignerPath) ?? await _host.DocumentStore.OpenAsync(info.DesignerPath, _host.Lifetime);
        var match = Regex.Match(designer.Content, @"\bstatic\s+[\w.\[\]]+\s+(" + Regex.Escape(property) + @")\s*\{");
        if (!match.Success)
        {
            _host.ReportStatus($"{property} is not in {info.DesignerName}; save the .resx to regenerate it, then rename again.");
            return false;
        }
        _host.ShowDocumentInBackground(designer);
        return await _host.RenameCSharpSymbolAsync(designer, match.Groups[1].Index, newName);
    }

    /// <summary>Whether the .resx has a strongly typed class, read from open documents first and the disk otherwise.</summary>
    public async Task<ResxClassInfo> DescribeClassAsync(string neutralPath, CancellationToken token)
    {
        var store = _host.DocumentStore;
        var designerPath = Path.Combine(Path.GetDirectoryName(neutralPath) ?? "", Path.GetFileNameWithoutExtension(neutralPath) + ".Designer.cs");
        return await Task.Run(async () =>
        {
            var designer = store.Find(designerPath)?.Content ?? await ReadDiskAsync(designerPath, token);
            var project = ResxProject.FindProjectFile(neutralPath);
            var projectText = project is null ? null : store.Find(project)?.Content ?? await ReadDiskAsync(project, token);
            return ResxClassInfo.Describe(neutralPath, designer, project, projectText);
        }, token);
    }

    private static async Task<string?> ReadDiskAsync(string path, CancellationToken token)
    {
        try
        {
            return File.Exists(path) ? TextEncoding.Decode(await File.ReadAllBytesAsync(path, token)).Text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ Generated class
    private void OnSaved(DocumentState document)
    {
        if (document.Extension != ".resx" || ResxFamily.Split(document.Path).Culture.Length != 0) return;
        _host.GuardAsync(() => RegenerateAsync(document)).Forget(_host.ReportFault);
    }

    /// <summary>
    /// Brings the generated class of a saved neutral .resx up to date, as Visual Studio's custom tool does and MSBuild does not.
    /// It is written without asking only when it is this editor's own untouched output or the project names the generator for
    /// it; a class kept by hand or by another tool is shown for review, and a class with unsaved edits is left alone.
    /// </summary>
    public async Task RegenerateAsync(DocumentState neutral)
    {
        var text = neutral.Content;
        string? previous = null;
        if (_savedResx.TryGetValue(neutral.Path, out var saved))
        {
            try
            {
                previous = await saved;
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {
                previous = null;
            }
        }
        _savedResx[neutral.Path] = Task.FromResult<string?>(text);
        var info = await DescribeClassAsync(neutral.Path, _host.Lifetime);
        if (!info.HasClass) return;
        if (ResxFile.TryParse(text, out var error) is not { } parsed)
        {
            _host.ReportStatus($"{info.DesignerName} was not updated: {neutral.Name} cannot be read. {error}");
            return;
        }
        var directory = Path.GetDirectoryName(neutral.Path) ?? "";
        Func<string, string?> readFile = relative => ReadLinkedText(directory, relative);
        var open = _host.DocumentStore.Find(info.DesignerPath);
        var designerText = open?.Content ?? await ReadDiskAsync(info.DesignerPath, _host.Lifetime);
        var (generated, skipped, decision) = await Task.Run(() =>
        {
            var code = ResxClassGenerator.Generate(parsed.Entries, info.Options!, out var skips, readFile);
            return (code, skips, info.RegenerationOnSave(designerText, code, previous, readFile));
        });
        if (decision == ResxRegeneration.Unchanged) return;
        if (open is { IsDirty: true })
        {
            _host.ReportStatus($"{info.DesignerName} has unsaved changes, so it was not updated from {neutral.Name}. Save or undo them, then save {neutral.Name} again.");
            return;
        }
        foreach (var skip in skipped) _host.AppendOutput($"{info.DesignerName}: no property for {skip.Name}. {skip.Reason}");
        if (decision == ResxRegeneration.Review)
        {
            var warning = $"{info.DesignerName} is not the class this editor generated from the saved {neutral.Name}, and the project names no generator for it: it may be kept by hand or by another tool. Accepting replaces all of it.";
            if (await _host.ReviewAndApplyAsync($"Update {info.DesignerName}", [new(info.DesignerPath, designerText ?? "", generated, $"Regenerate from {neutral.Name}")], warning))
                _host.ReportStatus($"Updated {info.DesignerName}. Save it to keep it.");
            else _host.ReportStatus($"{info.DesignerName} was left as it is.");
            return;
        }
        if (open is not null)
        {
            if (open.Content != designerText)
            {
                _host.ReportStatus($"{info.DesignerName} changed while it was generated; save {neutral.Name} again to update it.");
                return;
            }
            open.Content = generated;
            if (await _host.SaveDocumentAsync(open)) _host.ReportStatus($"Saved {neutral.Name} and updated {info.DesignerName}");
            return;
        }
        if (await Task.Run(() => WriteIfUnchangedAsync(info.DesignerPath, designerText, generated, _host.Lifetime)))
            _host.ReportStatus($"Saved {neutral.Name} and updated {info.DesignerName}");
        else _host.ReportStatus($"{info.DesignerName} changed on disk while it was generated; save {neutral.Name} again to update it.");
    }

    internal static string? ReadLinkedText(string directory, string relative)
    {
        try
        {
            var path = Path.GetFullPath(Path.Combine(directory, relative.Replace('\\', Path.DirectorySeparatorChar)));
            return File.Exists(path) && new FileInfo(path).Length < 1024 * 1024 ? TextEncoding.Decode(File.ReadAllBytes(path)).Text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes the class in the file's own encoding (UTF-8 with a byte order mark for a new file, as Visual Studio writes it), as
    /// long as the file still holds <paramref name="expected"/> (null: no file), the text the decision to write was made on.
    /// </summary>
    private static async Task<bool> WriteIfUnchangedAsync(string path, string? expected, string text, CancellationToken token)
    {
        Encoding encoding = new UTF8Encoding(true);
        if (File.Exists(path))
        {
            var (current, existing) = TextEncoding.Decode(await File.ReadAllBytesAsync(path, token));
            if (current != expected) return false;
            encoding = existing;
        }
        else if (expected is not null) return false;
        var (bytes, _) = TextEncoding.Encode(text, encoding);
        await AtomicFile.WriteAsync(path, bytes, token);
        return true;
    }

    /// <summary>Adds a generated class to a .resx that has none: the Designer.cs and, in an SDK-style project, the items that name the generator.</summary>
    public async Task CreateClassAsync(string neutralPath, bool isPublic)
    {
        var info = await DescribeClassAsync(neutralPath, _host.Lifetime);
        if (info.HasClass)
        {
            _host.ReportStatus(info.Summary);
            return;
        }
        if (info.DesignerExists)
        {
            _host.ReportStatus($"{info.DesignerName} exists and was not generated from {Path.GetFileName(neutralPath)}. Rename or remove it first.");
            return;
        }
        if (info.Project is not { } project)
        {
            _host.ReportStatus($"No project file was found in or above the folder of {Path.GetFileName(neutralPath)}; the class takes its namespace from the project.");
            return;
        }
        var text = _host.DocumentStore.Find(neutralPath)?.Content ?? await ReadDiskAsync(neutralPath, _host.Lifetime);
        string? error = "it is missing.";
        if (text is null || ResxFile.TryParse(text, out error) is not { } parsed)
        {
            _host.ReportStatus($"{Path.GetFileName(neutralPath)} cannot be read: {error}");
            return;
        }
        var options = project.DefaultClassOptions(neutralPath, isPublic);
        var directory = Path.GetDirectoryName(neutralPath) ?? "";
        var code = ResxClassGenerator.Generate(parsed.Entries, options, relative => ReadLinkedText(directory, relative));
        var changes = new List<FileChange> { new(info.DesignerPath, "", code, "New strongly typed class") };
        var projectText = _host.DocumentStore.Find(project.ProjectPath)?.Content ?? await ReadDiskAsync(project.ProjectPath, _host.Lifetime);
        if (projectText is not null && project.WithGeneratorItems(projectText, neutralPath, isPublic) is { } withItems)
            changes.Add(new(project.ProjectPath, projectText, withItems, "Name the generator of the .resx"));
        var warnings = project.IsSdkStyle ? $"WpfStudio updates {info.DesignerName} each time {Path.GetFileName(neutralPath)} is saved."
            : $"This project lists its files: add {info.DesignerName} to its Compile items, and set the .resx's custom tool to {(isPublic ? "PublicResXFileCodeGenerator" : "ResXFileCodeGenerator")} for Visual Studio.";
        if (await _host.ReviewAndApplyAsync("Create strongly typed class", changes, warnings))
            _host.ReportStatus($"Created {info.DesignerName} ({(isPublic ? "public" : "internal")} {options.FullName}). Save all to write it.");
    }

    // ------------------------------------------------------------------ Move to resource
    /// <summary>
    /// Moves the string under the caret into a .resx: the user picks the .resx and the name, then one reviewed change adds the
    /// entry, updates the generated class and replaces the literal with the property.
    /// </summary>
    public Task MoveToResourceAsync(EditorViewModel editor) => _host.GuardAsync(() => MoveToResourceCoreAsync(editor));

    private async Task MoveToResourceCoreAsync(EditorViewModel editor)
    {
        if (!editor.CanMoveToResource)
        {
            _host.ReportStatus("Move to resource works in C# and XAML files.");
            return;
        }
        var state = editor.State;
        var text = state.Content;
        var literal = editor.IsCSharp ? StringLiteralLocator.FindCSharp(text, state.CaretOffset) : StringLiteralLocator.FindXamlAttribute(text, state.CaretOffset);
        if (literal is null)
        {
            _host.ReportStatus(editor.IsCSharp ? "Place the caret in a string literal to move it to a resource." : "Place the caret in an attribute's text to move it to a resource.");
            return;
        }
        if (literal.NotOffered is { } reason)
        {
            _host.ReportStatus(reason);
            return;
        }
        _host.ReportStatus("Looking for .resx files with a strongly typed class…");
        var (targets, sourceAssembly) = await FindTargetsAsync(state.Path, editor.IsXaml, _host.Lifetime);
        if (targets.Count == 0)
        {
            _host.ReportStatus("No .resx with a strongly typed class is in this project or the projects it references. Open a .resx and choose Create strongly typed class.");
            return;
        }
        _host.ReportStatus("Ready");
        var preview = literal.Value.Length > 60 ? literal.Value[..60] + "…" : literal.Value;
        var choice = await MoveToResource.ShowAsync($"\"{preview.Replace("\n", "⏎")}\" in {state.Name}", targets, literal.Value);
        if (choice is null) return;
        if (state.Content != text) throw new InvalidOperationException($"{state.Name} changed while the form was open. Move to resource again.");
        var changes = await BuildMoveChangesAsync(choice, state, literal, sourceAssembly, editor.IsXaml);
        if (await _host.ReviewAndApplyAsync("Move to resource", changes, choice.UseExisting ? $"{choice.Key} already holds this text; only the source changes." : ""))
            _host.ReportStatus($"Moved to {choice.Target.Options.ClassName}.{choice.Key}. Save all to write the files.");
    }

    private async Task<IReadOnlyList<FileChange>> BuildMoveChangesAsync(MoveToResourceChoice choice, DocumentState source, SourceString literal, string sourceAssembly, bool xaml)
    {
        var target = choice.Target;
        var options = target.Options;
        var property = ResxClassGenerator.PropertyName(choice.Key) ?? choice.Key;
        var changes = new List<FileChange>();
        if (!choice.UseExisting)
        {
            // The texts the review compares against are read now, so a .resx edited since the form opened is not overwritten.
            var before = _host.DocumentStore.Find(target.ResxPath)?.Content ?? await ReadDiskAsync(target.ResxPath, _host.Lifetime) ?? "";
            var resx = ResxFile.Parse(before);
            var after = ResxEdits.Add(resx, choice.Key, choice.Value);
            changes.Add(new(target.ResxPath, before, after, $"Add {choice.Key}"));
            var designerBefore = _host.DocumentStore.Find(target.Info.DesignerPath)?.Content ?? await ReadDiskAsync(target.Info.DesignerPath, _host.Lifetime) ?? "";
            var directory = Path.GetDirectoryName(target.ResxPath) ?? "";
            var designer = ResxClassGenerator.Generate(ResxFile.Parse(after).Entries, options, relative => ReadLinkedText(directory, relative));
            if (designer != designerBefore) changes.Add(new(target.Info.DesignerPath, designerBefore, designer, designerBefore.Length == 0 ? "New strongly typed class" : $"Add the {property} property"));
        }
        var reference = new ResourceClassReference(options.Namespace, options.ClassName, target.AssemblyName, options.IsPublic);
        var rewritten = xaml ? ResourceReferenceRewriter.RewriteXaml(source.Content, literal.Span, reference, property, sourceAssembly)
            : ResourceReferenceRewriter.RewriteCSharp(source.Content, literal.Span, reference, property);
        // The source goes last, so its tab is the one in front when the change is applied.
        changes.Add(new(source.Path, source.Content, rewritten, xaml ? $"Use {{x:Static}} for {choice.Key}" : $"Use {options.ClassName}.{property}"));
        return changes;
    }

    /// <summary>The .resx files with a class in the source's project and the projects it references.</summary>
    internal async Task<(IReadOnlyList<ResxMoveTarget> Targets, string SourceAssembly)> FindTargetsAsync(string sourcePath, bool xaml, CancellationToken token)
    {
        var projects = _host.LoadedProjects;
        var owner = projects.FirstOrDefault(project => project.Files.Any(file => file.Path.Equals(sourcePath, StringComparison.OrdinalIgnoreCase)));
        var projectFiles = new List<string>();
        if (owner is not null)
        {
            projectFiles.Add(owner.ProjectPath);
            foreach (var dependency in owner.Dependencies ?? [])
                if (dependency is { Kind: "Project", Path: { Length: > 0 } path } && File.Exists(path)) projectFiles.Add(path);
        }
        var store = _host.DocumentStore;
        return await Task.Run(async () =>
        {
            if (projectFiles.Count == 0 && ResxProject.FindProjectFile(sourcePath) is { } found) projectFiles.Add(found);
            var sourceAssembly = owner?.AssemblyName ?? (projectFiles.Count > 0 ? ResxProject.Read(projectFiles[0], await ReadDiskAsync(projectFiles[0], token) ?? "", sourcePath).AssemblyName : "");
            var targets = new List<ResxMoveTarget>();
            foreach (var projectFile in projectFiles.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                foreach (var resx in NeutralResxFiles(Path.GetDirectoryName(projectFile)!))
                {
                    token.ThrowIfCancellationRequested();
                    var info = await DescribeClassAsync(resx, token);
                    // A .resx under a nested project's folder belongs to that project, not this one.
                    if (!info.HasClass || info.Project is null || !info.Project.ProjectPath.Equals(projectFile, StringComparison.OrdinalIgnoreCase)) continue;
                    var text = store.Find(resx)?.Content ?? await ReadDiskAsync(resx, token);
                    if (text is null || ResxFile.TryParse(text, out _) is not { } parsed) continue;
                    var designer = store.Find(info.DesignerPath)?.Content ?? await ReadDiskAsync(info.DesignerPath, token);
                    var unavailable = xaml && !info.Options!.IsPublic
                        ? $"{{x:Static}} needs a public class, and {info.Options.ClassName} is internal. Set the .resx's generator to PublicResXFileCodeGenerator, or move the text from C# instead."
                        : null;
                    targets.Add(new(info, info.Project.AssemblyName, parsed, designer, Path.GetFileNameWithoutExtension(projectFile), unavailable));
                }
            }
            return ((IReadOnlyList<ResxMoveTarget>)targets.OrderBy(target => target.Unavailable is not null).ThenBy(target => target.ProjectName != (owner?.Name ?? target.ProjectName)).ThenBy(target => target.ResxPath, StringComparer.OrdinalIgnoreCase).ToArray(), sourceAssembly);
        }, token);
    }

    /// <summary>Neutral .resx files under a project folder, without build output; bounded, so a huge folder cannot stall the form.</summary>
    private static IEnumerable<string> NeutralResxFiles(string directory)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8 };
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(directory, "*.resx", options).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        int count = 0;
        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(directory, file);
            var first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            if (first.Equals("bin", StringComparison.OrdinalIgnoreCase) || first.Equals("obj", StringComparison.OrdinalIgnoreCase)) continue;
            if (ResxFamily.Split(file).Culture.Length != 0) continue;
            if (++count > 200) yield break;
            yield return file;
        }
    }
}
