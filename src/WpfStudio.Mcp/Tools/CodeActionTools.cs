using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <summary>A stretch of a file: from Line, Column up to EndLine, EndColumn, all 1-based. Start and end are the same for a caret.</summary>
public sealed record CodeRange(string Path, int Line, int Column, int EndLine, int EndColumn)
{
    public bool IsEmpty => Line == EndLine && Column == EndColumn;
}

/// <summary>A fix or refactoring the IDE's Ctrl+. offers. <paramref name="Kind"/> is "Fix" or "Refactor".</summary>
public sealed record StudioCodeAction(string Id, string Title, string Kind);

/// <param name="Version">The version of the document the actions were worked out for: the editor's for an open file, 0 for a file read from disk.</param>
/// <param name="Status">Why no action could be offered, when the language service says.</param>
public sealed record StudioCodeActions(long Version, IReadOnlyList<StudioCodeAction> Actions, string? Status = null);

/// <param name="Applied">The user accepted the change in the IDE's review and it was made. False when they declined.</param>
public sealed record CodeActionOutcome(string Title, bool Applied, IReadOnlyList<CodeFileEdit> Files, IReadOnlyList<string> Warnings);

/// <summary>
/// The IDE's quick actions (Ctrl+.). Every member may be called from any thread, and throws <see cref="InvalidOperationException"/>
/// with a sentence for the model when the language service is not running or the file is not part of the solution.
/// </summary>
public interface ICodeActionsHost
{
    /// <summary>The fixes and refactorings for the range, as the editor's Ctrl+. lists them.</summary>
    Task<StudioCodeActions> GetCodeActionsAsync(CodeRange range, CancellationToken cancellationToken);
    /// <summary>
    /// Works out the action listed for <paramref name="version"/> of the file and shows its change in the IDE's review, as Ctrl+. does,
    /// waiting for the user's answer. Refused when the file is no longer at that version.
    /// </summary>
    /// <param name="saveDocuments">The user lets tools save open documents: changed files that had no unsaved edits are saved.</param>
    Task<CodeActionOutcome> ApplyCodeActionAsync(string path, long version, string id, bool saveDocuments, CancellationToken cancellationToken);
}

/// <param name="Id">Pass it to code_apply_action. It stands for this action on this version of the file only.</param>
/// <param name="Kind">fix (repairs a diagnostic) or refactor.</param>
public sealed record CodeActionRow(string Id, string Title, string Kind);

public sealed record CodeActionList(string Path, int Line, int Column, int EndLine, int EndColumn, IReadOnlyList<CodeActionRow> Actions, bool Truncated, string? Note = null);

/// <param name="Applied">The change was made. False when the user declined it in the IDE's review.</param>
public sealed record CodeActionResult(bool Applied, string Title, int Files, int Edits, IReadOnlyList<RenameFile> Changes, bool Truncated, IReadOnlyList<string>? Warnings = null, string? Note = null);

/// <summary>The fixes and refactorings of the IDE's light bulb (Ctrl+.), listed and applied the way the editor does.</summary>
public sealed class CodeActionToolProvider(ICodeActionsHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "code-actions";
    public string Title => "Quick actions";
    public string Summary => "List the fixes and refactorings the editor's Ctrl+. offers at a place in a C# file, and apply one through the IDE's change review.";

    public string Instructions =>
        """
        code_actions lists what Ctrl+. offers at a place or over a range: fixes for the diagnostics there (add a using, implement an interface, generate a member) and refactorings (extract a method, introduce a variable, convert a loop). code_apply_action applies one by the id code_actions gave: the user sees the change in the IDE's review and accepts or declines it. An id stands for one version of the file; after the file changes, list again.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new CodeActionTools(host, studio, options));
}

internal sealed class CodeActionTools(ICodeActionsHost host, IStudioHost studio, StudioMcpOptions options)
{
    private const int MostActions = 100;

    [McpServerTool(Name = "code_actions", Title = "Fixes and refactorings at a place", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the quick fixes and refactorings the IDE's Ctrl+. offers at a place in a C# file, or over a range when endLine and endColumn are given (a range offers refactorings such as extract method). Each has an id for code_apply_action, a title and a kind: fix or refactor. Fixes are offered where a diagnostic is, so take the line and column from problems_list or code_diagnostics. The list is for the text the IDE has now, unsaved edits included; an id stops working once the file changes.")]
    public async Task<CodeActionList> Actions(
        [Description("A .cs file: a full path, or one relative to the folder of the open solution.")] string path,
        [Description("1-based line of the place, or of the start of the range.")] int line,
        [Description("1-based column of the place, or of the start of the range.")] int column,
        [Description("1-based line where the range ends. Leave out for a place.")] int? endLine = null,
        [Description("1-based column where the range ends, just after its last character. Leave out for a place.")] int? endColumn = null,
        CancellationToken cancellationToken = default)
    {
        string full = await CSharpFileAsync(path, cancellationToken).ConfigureAwait(false);
        if (line < 1 || column < 1 || endLine is < 1 || endColumn is < 1) throw new McpException("line, column, endLine and endColumn are 1-based.");
        if ((endLine is null) != (endColumn is null)) throw new McpException("Give both endLine and endColumn for a range, or neither for a place.");
        int toLine = endLine ?? line, toColumn = endColumn ?? column;
        if (toLine < line || (toLine == line && toColumn < column)) throw new McpException("The range ends before it starts. endLine and endColumn come after line and column.");
        var found = await host.GetCodeActionsAsync(new(full, line, column, toLine, toColumn), cancellationToken).ConfigureAwait(false);
        var rows = found.Actions.Take(MostActions).Select(action => new CodeActionRow(Encode(found.Version, action.Id), action.Title, action.Kind.ToLowerInvariant())).ToArray();
        string? note = rows.Length == 0
            ? found.Status ?? "Nothing is offered here. Fixes are offered on a diagnostic (problems_list and code_diagnostics give its line and column), refactorings on a name, a statement or a selected range."
            : rows.Length < found.Actions.Count ? $"{found.Actions.Count - rows.Length} more are not shown. Point at a narrower place to see them." : null;
        return new(full, line, column, toLine, toColumn, rows, rows.Length < found.Actions.Count, note);
    }

    [McpServerTool(Name = "code_apply_action", Title = "Apply a fix or refactoring", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Applies one action code_actions listed, by its id. The IDE works out the change and shows it to the user in its change review, as for its own Ctrl+., and the call waits for their answer: applied is false when they declined. It is refused, changing nothing, when the file changed since code_actions listed the action; list again then. Once accepted, the changed files are saved when the user turned on 'Agents may save open documents', except files that already had unsaved edits; otherwise they are left unsaved in the editor. The result lists every file with whether it was saved. The user can take the change back with 'Undo last workspace edit'.")]
    public async Task<CodeActionResult> Apply(
        [Description("The file the action was listed for, as given to code_actions.")] string path,
        [Description("The action's id from code_actions.")] string id,
        CancellationToken cancellationToken = default)
    {
        string full = await CSharpFileAsync(path, cancellationToken).ConfigureAwait(false);
        var (version, actionId) = Decode(id);
        var outcome = await host.ApplyCodeActionAsync(full, version, actionId, options.AllowSaveDocuments, cancellationToken).ConfigureAwait(false);
        var files = outcome.Files.OrderByDescending(f => f.Edits).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var unsaved = files.Where(f => outcome.Applied && !f.Saved).ToArray();
        var failed = unsaved.Where(f => f.SaveError is not null).ToArray();
        string note = !outcome.Applied ? "The user declined the change in the IDE's review, or the code changed while it was open. Nothing was changed."
            : failed.Length > 0 ? $"The change was made, but {failed.Length} of the files could not be saved (saveError says why) and hold it in the editor only. Ask the user to save them."
            : unsaved.Length > 0 && !options.AllowSaveDocuments ? $"The change was made in the editor and left unsaved, because agents may not save the user's documents: {unsaved.Length} of the files on disk do not have it yet. editor_read shows the new text; ask the user to save. " + DocumentSaving.Hint
            : unsaved.Length > 0 ? $"The change was made. {unsaved.Length} of the files had unsaved edits and hold it in the editor only; ask the user to save them, or call editor_save_all."
            : "The change was made and saved. problems_list says whether everything still compiles.";
        return new(outcome.Applied, outcome.Title, files.Length, files.Sum(f => f.Edits),
            [.. files.Take(200).Select(f => new RenameFile(f.Path, f.Edits, f.Created ? true : null, outcome.Applied ? f.Saved : null, f.SaveError))], files.Length > 200,
            outcome.Warnings.Count == 0 ? null : [.. outcome.Warnings.Take(20).Select(w => ToolInput.Clip(w, 500)!)], note);
    }

    private async Task<string> CSharpFileAsync(string path, CancellationToken cancellationToken)
    {
        string full = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        if (!full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) throw new McpException($"Quick actions are offered in C# files, and {Path.GetFileName(full)} is not one.");
        if (!File.Exists(full)) throw new McpException($"There is no file at {full}.");
        return full;
    }

    /// <summary>The id a model passes back: the document version the action belongs to, and the language service's own id for it.</summary>
    internal static string Encode(long version, string id) => version.ToString(CultureInfo.InvariantCulture) + "." + id;

    internal static (long Version, string Id) Decode(string? id)
    {
        string text = (id ?? "").Trim();
        int dot = text.IndexOf('.');
        if (dot <= 0 || dot == text.Length - 1 || !long.TryParse(text.AsSpan(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out long version))
            throw new McpException($"'{text}' is not an id code_actions gave. Call code_actions and pass one of the ids it lists.");
        return (version, text[(dot + 1)..]);
    }
}
