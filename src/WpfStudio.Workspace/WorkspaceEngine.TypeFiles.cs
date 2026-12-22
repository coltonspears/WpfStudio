using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Move type to its own file, rename a file after its type, and sync namespaces with folders. Each computes its edits for the change
/// review; nothing here writes a file.
/// </summary>
public sealed partial class WorkspaceEngine
{
    private const int TypeFileXamlCharacters = 4_000_000;

    public async Task<TypeFileOffer> GetTypeFileOfferAsync(TypeFileRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Document document;
        try
        {
            document = GetDocument(request.Path, request.Version);
        }
        catch (Exception exception) when (exception is InvalidOperationException or FileNotFoundException)
        {
            return new(request.Version, MoveProblem: exception.Message, RenameProblem: exception.Message);
        }
        if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not CompilationUnitSyntax root || document.FilePath is not { } path)
            return new(request.Version, MoveProblem: "Open a C# source file first.", RenameProblem: "Open a C# source file first.");
        var existing = ExistingTypeFileText(document.Project.Solution);
        var (target, moveProblem) = TypeFileMover.Find(root, path, request.Position, existing);
        var (rename, renameProblem) = TypeFileRenamer.Find(root, path, candidate => existing(candidate) is not null);
        var moveTitle = target is null ? null
            : $"Move {TypeFileSyntax.Name(target.Type)} to {Path.GetFileName(target.Path)}" + (target.OnlyType ? $" (renames {Path.GetFileName(path)})" : "");
        return new(request.Version, moveTitle, moveProblem, rename is null ? null : $"Rename {Path.GetFileName(path)} to {Path.GetFileName(rename.NewPath)}", renameProblem);
    }

    public async Task<TypeFileEditResult> MoveTypeToFileAsync(TypeFileRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        var existing = ExistingTypeFileText(document.Project.Solution);
        TypeFileMovePlan plan;
        try
        {
            plan = await TypeFileMover.PlanAsync(document, request.Position, existing, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException refused)
        {
            return new(null, refused.Message);
        }
        var oldName = Path.GetFileName(plan.OldPath);
        var newName = Path.GetFileName(plan.NewPath);
        if (plan.IsRename) return new(null, RenameFrom: plan.OldPath, RenameTo: plan.NewPath, Summary: $"Renamed {oldName} to {newName}: {plan.TypeName} was the only type in it");
        var before = (await document.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
        var documents = new List<DocumentEdits> { new(plan.OldPath, request.Version, [Difference(before, plan.OldText!)], TextHash(before)) };
        if (plan.ReplacesEmptyFile && existing(plan.NewPath) is { } empty)
        {
            long version;
            lock (_gate) version = _documents.Version(Path.GetFullPath(plan.NewPath));
            documents.Add(new(plan.NewPath, version, [new TextEdit(0, empty.Length, plan.NewText!)], TextHash(empty)));
        }
        else documents.Add(new(plan.NewPath, 0, [new TextEdit(0, 0, plan.NewText!)], null, Create: true));
        return new(new WorkspaceEditResult(documents, []), Summary: $"Moved {plan.TypeName} to {newName}");
    }

    public async Task<TypeFileEditResult> RenameFileToTypeAsync(TypeFileRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not CompilationUnitSyntax root || document.FilePath is not { } path)
            return new(null, "Open a C# source file first.");
        var existing = ExistingTypeFileText(document.Project.Solution);
        var (plan, problem) = TypeFileRenamer.Find(root, path, candidate => existing(candidate) is not null);
        return plan is null ? new(null, problem)
            : new(null, RenameFrom: plan.OldPath, RenameTo: plan.NewPath, Summary: $"Renamed {Path.GetFileName(plan.OldPath)} to {Path.GetFileName(plan.NewPath)}");
    }

    public async Task<TypeFileEditResult> SyncNamespacesAsync(TypeFileSyncRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Solution solution;
        Dictionary<string, long> versions;
        XamlDocumentOverlay[] synchronized;
        (ProjectId Project, string[] Files)[] inventory;
        bool inventoryMissing;
        lock (_gate)
        {
            solution = RequireSolution();
            versions = _documents.Versions();
            synchronized = _documents.XamlOverlays();
            inventory = _ownership.Files.Select(pair => (pair.Key, pair.Value)).ToArray();
            inventoryMissing = solution.Projects.Any(project => !_ownership.IsEvaluated(project.Id));
        }
        var overlays = new Dictionary<string, XamlDocumentOverlay>(StringComparer.OrdinalIgnoreCase);
        foreach (var overlay in (request.XamlOverlays ?? []).Concat(synchronized)) overlays.TryAdd(Path.GetFullPath(overlay.Path), overlay);
        var xaml = new List<TypeFileXamlFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long characters = 0;
        foreach (var (projectId, files) in inventory)
        {
            if (solution.GetProject(projectId) is not { } project) continue;
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seen.Add(file) || IsGenerated(file)) continue;
                string? text = overlays.TryGetValue(file, out var open) ? open.Text : null;
                if (text is null)
                {
                    try
                    {
                        text = new FileInfo(file).Length > TypeFileXamlCharacters ? null : await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        text = null;
                    }
                }
                if (text is null || (characters += text.Length) > TypeFileXamlCharacters * 4L) continue;
                xaml.Add(new(file, text, open?.Version ?? 0, project.AssemblyName));
            }
        }
        var plan = await TypeFileNamespaceSync.PlanAsync(solution, request, xaml, cancellationToken).ConfigureAwait(false);
        var notes = plan.Notes.ToList();
        if (inventoryMissing && request.UpdateXaml) notes.Insert(0, "Some projects' XAML files could not be listed, so their code-behind files were left alone. Reload the workspace and try again.");
        if (plan.Files.Count == 0)
            return new(null, plan.Moved == 0 && plan.Skipped == 0 ? "Every file in scope already declares the namespace of its folder." : string.Join(" ", notes.Prepend("Nothing to change.")));
        var documents = plan.Files.Select(file => new DocumentEdits(file.Path,
            overlays.TryGetValue(file.Path, out var open) ? open.Version : versions.GetValueOrDefault(Path.GetFullPath(file.Path)), file.Edits, TextHash(file.Before))).ToArray();
        var others = plan.Files.Count - plan.Moved;
        return new(new WorkspaceEditResult(documents, notes),
            Summary: $"{plan.Moved} {(plan.Moved == 1 ? "file changes its" : "files change their")} namespace" + (others > 0 ? $"; {others} other {(others == 1 ? "file follows" : "files follow")}" : "")
                + (plan.Skipped > 0 ? $"; {plan.Skipped} left alone" : ""));
    }

    /// <summary>The text of a file the type-file refactorings would write to: its synchronized buffer, its loaded document, or the disk. Null when there is no such file.</summary>
    private Func<string, string?> ExistingTypeFileText(Solution solution) => path =>
    {
        path = Path.GetFullPath(path);
        string? open;
        lock (_gate) open = _documents.Text(path);
        if (open is not null) return open;
        foreach (var id in solution.GetDocumentIdsWithFilePath(path))
            if (solution.GetDocument(id) is { } document && document.TryGetText(out var text)) return text.ToString();
        if (!File.Exists(path)) return null;
        try
        {
            return new FileInfo(path).Length > 2_000_000 ? "(large)" : File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "(unreadable)";
        }
    };

    /// <summary>One edit replacing what differs between two texts: everything between their common start and their common end.</summary>
    private static TextEdit Difference(string before, string after)
    {
        var prefix = 0;
        var limit = Math.Min(before.Length, after.Length);
        while (prefix < limit && before[prefix] == after[prefix]) prefix++;
        var suffix = 0;
        while (suffix < limit - prefix && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix]) suffix++;
        return new TextEdit(prefix, before.Length - prefix - suffix, after[prefix..(after.Length - suffix)]);
    }
}
