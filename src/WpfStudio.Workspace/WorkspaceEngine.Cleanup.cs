using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>Code cleanup and format on save for C#: computes edits only; the shell reviews and applies them.</summary>
public sealed partial class WorkspaceEngine
{
    public async Task<WorkspaceEditResult> CleanupDocumentAsync(CodeCleanupRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        var before = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var (cleaned, warnings) = await CSharpCodeCleanup.ApplyAsync(document, request.Options, request.FormatSpans, cancellationToken).ConfigureAwait(false);
        var changes = await cleaned.GetTextChangesAsync(document, cancellationToken).ConfigureAwait(false);
        return new([new(document.FilePath!, request.Version, changes.Select(ToEdit).ToArray(), TextHash(before.ToString()))], warnings);
    }

    public async Task<WorkspaceEditResult> CleanupScopeAsync(CodeCleanupScopeRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        Solution solution;
        Dictionary<string, long> versions;
        lock (_gate)
        {
            if (_pages.Pending) throw new InvalidOperationException("Current XAML fields are being synchronized; run the cleanup again.");
            solution = RequireSolution();
            versions = _documents.Versions();
        }
        var projects = request.ProjectPath is null ? solution.Projects
            : solution.Projects.Where(project => project.FilePath is { } path && Path.GetFullPath(path).Equals(Path.GetFullPath(request.ProjectPath), StringComparison.OrdinalIgnoreCase));
        var documents = new List<DocumentEdits>();
        var warnings = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0, listed = 0;
        foreach (var project in projects.Where(project => project.Language == LanguageNames.CSharp))
        {
            foreach (var document in project.Documents)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // A file linked into several projects, or several target frameworks, is cleaned once.
                if (document.FilePath is not { } path || !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || !seen.Add(path)) continue;
                if (IsGenerated(path) || !File.Exists(path) || await CSharpCodeCleanup.IsGeneratedAsync(document, cancellationToken).ConfigureAwait(false)) continue;
                var before = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
                var (cleaned, fileWarnings) = await CSharpCodeCleanup.ApplyAsync(document, request.Options, null, cancellationToken).ConfigureAwait(false);
                if (fileWarnings.Count != 0)
                {
                    skipped++;
                    if (listed++ < 20) warnings.AddRange(fileWarnings.Select(warning => $"{Path.GetFileName(path)}: {warning}"));
                }
                var changes = await cleaned.GetTextChangesAsync(document, cancellationToken).ConfigureAwait(false);
                if (!changes.Any()) continue;
                documents.Add(new(path, versions.GetValueOrDefault(Path.GetFullPath(path)), changes.Select(ToEdit).ToArray(), TextHash(before.ToString())));
            }
        }
        // Each file's edits carry the hash of the text they were computed from; the shell refuses any that changed since.
        if (skipped > 20) warnings.Add($"{skipped - 20} more files had cleanup steps skipped.");
        return new(documents, warnings);
    }
}
