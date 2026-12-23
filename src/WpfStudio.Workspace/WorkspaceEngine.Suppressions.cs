using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    /// <summary>
    /// The edits that suppress one C# problem, in source or in the project's suppression file, for the change review. Compiler errors
    /// cannot be suppressed, and the suppression file only reaches analyzer rules, so those are refused with what to do instead.
    /// </summary>
    public async Task<WorkspaceEditResult> SuppressDiagnosticAsync(SuppressDiagnosticRequest request, CancellationToken cancellationToken)
    {
        await EnsurePageProjectionAsync(cancellationToken).ConfigureAwait(false);
        var document = GetDocument(request.Path, request.Version);
        if (document.Project.Language != LanguageNames.CSharp) throw new InvalidOperationException("Only problems in C# files can be suppressed.");
        if (!Core.EditorConfig.EditorConfigSeverityWriter.IsValidId(request.Id)) throw new InvalidOperationException("This problem has no rule id to suppress.");
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        // The problem's line is the one #line maps it to, as ToDiagnostic and builds report it; its span is the text's own.
        var tree = await document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false);
        var span = DiagnosticSuppression.Locate(text, request.Start, request.Length, request.Line, request.Column, tree);
        bool compiler = IsCompilerId(request.Id);
        if (compiler)
        {
            var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            var line = text.Lines.GetLineFromPosition(span.Start).Span;
            // A warning the build treats as an error can be suppressed; an error the language defines cannot.
            if (model?.GetDiagnostics(line, cancellationToken).Any(d => d.Id == request.Id && d.Severity == DiagnosticSeverity.Error && !d.IsWarningAsError) == true)
                throw new InvalidOperationException($"{request.Id} is a compiler error, which cannot be suppressed. Fix the code instead.");
        }
        CodeActionFileChange change;
        if (request.Target == SuppressionTarget.Source)
            change = await DiagnosticSuppression.InSourceAsync(document, request.Id, span, cancellationToken).ConfigureAwait(false);
        else
        {
            if (compiler) throw new InvalidOperationException($"A suppression file does not reach compiler warnings such as {request.Id}. Suppress it in source, or set the rule's severity.");
            var descriptor = Descriptor(document.Project, request.Id);
            var (path, existing) = await SuppressionFileAsync(document, cancellationToken).ConfigureAwait(false);
            change = await DiagnosticSuppression.InSuppressionFileAsync(document, request.Id, descriptor?.Category ?? "Usage", descriptor?.Title.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
                span, path, existing, cancellationToken).ConfigureAwait(false);
        }
        Dictionary<string, long> versions;
        lock (_gate) versions = _documents.Versions();
        var edits = change.Changes.Select(ToEdit).ToArray();
        var edit = change.Before is null
            ? new DocumentEdits(change.Path, 0, edits, null, Create: true)
            : new DocumentEdits(change.Path, versions.GetValueOrDefault(Path.GetFullPath(change.Path)), edits, TextHash(change.Before.ToString()));
        return new([edit], []);
    }

    private static bool IsCompilerId(string id) => id.Length > 2 && id.StartsWith("CS", StringComparison.Ordinal) && !id.AsSpan(2).ContainsAnyExceptInRange('0', '9');

    /// <summary>The project's <c>GlobalSuppressions.cs</c> beside its project file, and its text: the workspace's when it is a document, the disk's when not yet.</summary>
    private async Task<(string Path, SourceText? Text)> SuppressionFileAsync(Document document, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(document.Project.FilePath) ?? Path.GetDirectoryName(document.FilePath)
            ?? throw new InvalidOperationException("This project has no folder to put a suppression file in.");
        var path = Path.GetFullPath(Path.Combine(folder, DiagnosticSuppression.FileName));
        string? open;
        lock (_gate) open = _documents.Text(path);
        if (open is not null) return (path, SourceText.From(open));
        if (document.Project.Documents.FirstOrDefault(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase)) is { } existing)
            return (path, await existing.GetTextAsync(cancellationToken).ConfigureAwait(false));
        if (File.Exists(path)) return (path, SourceText.From(await SharedFile.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)));
        return (path, null);
    }

    /// <summary>The descriptor of a rule, from the analyzers the project references and the IDE's own, for its category and title.</summary>
    private static DiagnosticDescriptor? Descriptor(Project project, string id)
    {
        foreach (var analyzer in project.AnalyzerReferences.SelectMany(reference => reference.GetAnalyzers(project.Language)).Concat(CodeActionCatalog.BuiltInAnalyzers))
        {
            try
            {
                if (analyzer.SupportedDiagnostics.FirstOrDefault(descriptor => descriptor.Id == id) is { } found) return found;
            }
            catch (Exception exception) when (exception is not OperationCanceledException) { }
        }
        return null;
    }
}
