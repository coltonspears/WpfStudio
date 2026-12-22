using System.ComponentModel;
using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Contracts;

namespace WpfStudio.Mcp.Tools;

/// <summary>A place in a file where a symbol's name is written. Line and column are 1-based.</summary>
public sealed record CodePosition(string Path, int Line, int Column);

/// <param name="Saved">The file on disk has the change. False when the change is only in the editor: the file already had unsaved edits, saving is not allowed, or the save failed.</param>
/// <param name="SaveError">Why saving this file failed, when it did.</param>
public sealed record CodeFileEdit(string Path, int Edits, bool Created = false, bool Saved = false, string? SaveError = null);

/// <summary>What a rename changes, and whether it was done.</summary>
public sealed record CodeRename(IReadOnlyList<CodeFileEdit> Files, IReadOnlyList<string> Warnings, bool Applied);

/// <param name="Changed">Formatting changed the text.</param>
/// <param name="Saved">The file on disk has the formatted text.</param>
/// <param name="NotFormatted">Why formatting could not run, when it could not. Changed is then false and means nothing.</param>
public sealed record CodeFormat(bool Changed, bool Saved, string? NotFormatted = null);

/// <summary>
/// The language service as the IDE's editor uses it. A position is in the text the IDE has: the editor's for an open
/// file, the file on disk otherwise. Every member may be called from any thread.
/// </summary>
/// <remarks>Members throw <see cref="InvalidOperationException"/> with a sentence for the model when the service is not running, the file is not part of the solution or the position is outside the text.</remarks>
public interface ICodeHost
{
    /// <summary>Declarations whose name matches, best first, each at its name.</summary>
    Task<IReadOnlyList<SymbolSearchResult>> FindSymbolsAsync(string name, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<OutlineEntry>> GetOutlineAsync(string path, CancellationToken cancellationToken);
    Task<DefinitionResult> FindDefinitionAsync(CodePosition position, CancellationToken cancellationToken);
    Task<SymbolReferenceResult> FindReferencesAsync(CodePosition position, CancellationToken cancellationToken);
    Task<IReadOnlyList<SourceLocation>> FindImplementationsAsync(CodePosition position, CancellationToken cancellationToken);
    Task<QuickInfoResult?> GetSymbolInfoAsync(CodePosition position, CancellationToken cancellationToken);
    /// <summary>Works out a rename and, when <paramref name="apply"/>, makes it the way the IDE's own rename does.</summary>
    /// <param name="saveDocuments">The user lets tools save open documents: changed files that had no unsaved edits are saved.</param>
    Task<CodeRename> RenameAsync(CodePosition position, string newName, bool apply, bool saveDocuments, CancellationToken cancellationToken);
    /// <param name="save">The user lets tools save open documents: a file that had no unsaved edits is saved once formatted.</param>
    Task<CodeFormat> FormatAsync(string path, bool save, CancellationToken cancellationToken);
}

/// <param name="Kind">class, method, property and so on.</param>
/// <param name="Type">The type of a field or property, or what a method returns.</param>
/// <param name="Container">The type or namespace the symbol is declared in.</param>
public sealed record OutlineRow(string Name, string Kind, int Line, int Column, string? Type = null, string? Container = null);

public sealed record OutlineResult(string Path, int Total, IReadOnlyList<OutlineRow> Symbols, int? NextOffset = null, string? Note = null);

/// <param name="Text">The line of source at that place.</param>
public sealed record CodePlace(string Path, int Line, int Column, string? Text = null, string? Project = null);

public sealed record PlaceList(int Total, IReadOnlyList<CodePlace> Places, bool Truncated, string? Note = null);

public sealed record ReferenceRow(int Line, int Column, string? Text = null);

/// <param name="Count">References in this file that are on this page.</param>
public sealed record ReferenceFile(string Path, int Count, IReadOnlyList<ReferenceRow> References);

/// <param name="Total">All references found, of which this page holds some, grouped by file.</param>
public sealed record ReferenceList(int Total, int Files, IReadOnlyList<ReferenceFile> ByFile, int? NextOffset = null, IReadOnlyList<string>? Warnings = null, string? Note = null);

public sealed record SymbolInfoSection(string Kind, string Text);

/// <param name="Signature">The declaration as the editor's hover shows it.</param>
/// <param name="Documentation">The symbol's documentation comment.</param>
/// <param name="More">Other sections of the hover: returns, exceptions, captured variables, and so on.</param>
public sealed record SymbolInfo(bool Found, string? Signature = null, string? Documentation = null, IReadOnlyList<SymbolInfoSection>? More = null, IReadOnlyList<string>? Tags = null, string? Note = null);

/// <param name="Saved">The file on disk has the change. Absent for a plan.</param>
/// <param name="SaveError">Why saving this file failed, when it did.</param>
public sealed record RenameFile(string Path, int Edits, bool? Created = null, bool? Saved = null, string? SaveError = null);

/// <param name="Applied">The rename was made. False for a plan.</param>
public sealed record RenameResult(bool Applied, string NewName, int Files, int Edits, IReadOnlyList<RenameFile> Changes, bool Truncated, IReadOnlyList<string>? Warnings = null, string? Note = null);

public sealed record FormatResult(string Path, bool Changed, bool Saved, string Message);

/// <summary>Code navigation and refactoring through the IDE's language service.</summary>
public sealed class CodeToolProvider(ICodeHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "code";
    public string Title => "Code analysis";
    public string Summary => "Ask the language service about C# code: outline, definition, references, implementations, symbol documentation, rename and format.";

    public string Instructions =>
        """
        The code_ tools answer from the compiler's model of the solution, so they are exact where a text search guesses: code_references finds every use of a symbol and nothing else, across C# and XAML.
        Say which symbol you mean in one of two ways. By place: path, line and column (1-based) of any spot where its name is written. Or by name: symbol, such as Checkout, Cart.Checkout or Shop.Orders.Cart; when several declarations have that name the error lists them, and adding path (and line) or more of the qualified name picks one. studio_find_symbol searches declarations by part of a name.
        The tools read the text the IDE has: the editor's for a file open there, otherwise the file on disk as it is now.
        code_rename is the safe way to rename: it changes the declaration and every use together. Call it first without apply to see what it would change.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new CodeTools(host, studio, options));
}

internal sealed class CodeTools(ICodeHost host, IStudioHost studio, StudioMcpOptions options)
{
    private const string PathHelp = "A place where the symbol's name is written: the file, as a full path or relative to the folder of the open solution. With symbol, it picks the declaration in this file.";
    private const string LineHelp = "1-based line of that place. With symbol, it picks the declaration on this line.";
    private const string ColumnHelp = "1-based column of that place, on the symbol's name.";
    private const string SymbolHelp = "Instead of a place, the symbol's name: Checkout, Cart.Checkout or Shop.Orders.Cart.Checkout. No parameters.";

    [McpServerTool(Name = "code_outline", Title = "Outline of a C# file", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists what a C# file declares, in source order: namespaces, types and members, each with its kind, its type or return type, the type it belongs to, and the line and column of its name. Use it to see the shape of a file without reading all of it, and to get positions for the other code_ tools.")]
    public async Task<OutlineResult> Outline(
        [Description("A .cs file: a full path, or one relative to the folder of the open solution.")] string path,
        [Description("Skip this many declarations; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many declarations, 1 to 1000.")] int limit = 300,
        CancellationToken cancellationToken = default)
    {
        string full = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        if (!full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) throw new McpException($"code_outline reads C# files, and {Path.GetFileName(full)} is not one.");
        var entries = await host.GetOutlineAsync(full, cancellationToken).ConfigureAwait(false);
        var (page, next) = ToolInput.Page(entries, offset, limit, 1000);
        return new(full, entries.Count, [.. page.Select(e => new OutlineRow(e.Name, e.Kind, e.Line, e.Column, Empty(e.Type), Empty(e.Container)))], next,
            entries.Count == 0 ? "The file declares nothing." : null);
    }

    [McpServerTool(Name = "code_definition", Title = "Where a symbol is declared", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Finds where the symbol at a place is declared: the file, line and column of its declaration, with that line of source. A partial type has several. Use it to get from a use of a type or member to its code. A symbol from a package or the framework has no source in the solution; the note says so, and code_symbol_info describes it.")]
    public async Task<PlaceList> Definition(
        [Description(PathHelp)] string? path = null, [Description(LineHelp)] int? line = null, [Description(ColumnHelp)] int? column = null, [Description(SymbolHelp)] string? symbol = null,
        CancellationToken cancellationToken = default)
    {
        var position = await PositionAsync(path, line, column, symbol, cancellationToken).ConfigureAwait(false);
        var result = await host.FindDefinitionAsync(position, cancellationToken).ConfigureAwait(false);
        return Places(result.Locations, 50, result.Locations.Count == 0 ? result.Status ?? "There is no symbol with a declaration in source at that place." : result.Status);
    }

    [McpServerTool(Name = "code_references", Title = "Every use of a symbol", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Finds every place the symbol is used across the solution, in C# and in XAML, grouped by file, each with line, column and the line of source. It is exact: other symbols of the same name are not included. Use it before changing a signature or deleting a member to see what depends on it. Results are paged over references; warnings say when part of the solution could not be searched.")]
    public async Task<ReferenceList> References(
        [Description(PathHelp)] string? path = null, [Description(LineHelp)] int? line = null, [Description(ColumnHelp)] int? column = null, [Description(SymbolHelp)] string? symbol = null,
        [Description("Skip this many references; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many references, 1 to 500.")] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var position = await PositionAsync(path, line, column, symbol, cancellationToken).ConfigureAwait(false);
        var result = await host.FindReferencesAsync(position, cancellationToken).ConfigureAwait(false);
        if (!result.SymbolFound) throw new McpException($"There is no symbol at {Where(position)}. Point at a place where its name is written, or pass symbol.");
        var all = result.Locations.OrderBy(l => l.Path, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Line).ThenBy(l => l.Column).ToArray();
        var (page, next) = ToolInput.Page(all, offset, limit, 500);
        var files = page.GroupBy(l => l.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ReferenceFile(group.Key, group.Count(), [.. group.Select(l => new ReferenceRow(l.Line, l.Column, LineText(l)))])).ToArray();
        return new(all.Length, all.Select(l => l.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(), files, next, result.Warnings.Count == 0 ? null : [.. result.Warnings.Take(10).Select(w => ToolInput.Clip(w, 500)!)],
            all.Length == 0 ? "Nothing in the solution uses this symbol." : null);
    }

    [McpServerTool(Name = "code_implementations", Title = "Implementations of an interface or member", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Finds what implements or overrides the symbol: the types implementing an interface or deriving from a class, or the methods implementing an interface member or overriding a virtual one. Each with file, line, column and the line of source. Use it to get from an abstraction to the code that actually runs.")]
    public async Task<PlaceList> Implementations(
        [Description(PathHelp)] string? path = null, [Description(LineHelp)] int? line = null, [Description(ColumnHelp)] int? column = null, [Description(SymbolHelp)] string? symbol = null,
        [Description("At most this many places, 1 to 300.")] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var position = await PositionAsync(path, line, column, symbol, cancellationToken).ConfigureAwait(false);
        var locations = await host.FindImplementationsAsync(position, cancellationToken).ConfigureAwait(false);
        return Places(locations, Math.Clamp(limit, 1, 300), locations.Count == 0 ? "Nothing in the solution implements or overrides the symbol at that place, or there is no symbol there." : null);
    }

    [McpServerTool(Name = "code_symbol_info", Title = "Signature and documentation of a symbol", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Describes the symbol at a place the way the editor's hover does: its full signature with types, its documentation comment, and notes such as what it returns or which exceptions it documents. It works for symbols from packages and the framework too, by pointing at a place that uses them. Use it to learn a type or an overload without opening its source.")]
    public async Task<SymbolInfo> Info(
        [Description(PathHelp)] string? path = null, [Description(LineHelp)] int? line = null, [Description(ColumnHelp)] int? column = null, [Description(SymbolHelp)] string? symbol = null,
        CancellationToken cancellationToken = default)
    {
        var position = await PositionAsync(path, line, column, symbol, cancellationToken).ConfigureAwait(false);
        var info = await host.GetSymbolInfoAsync(position, cancellationToken).ConfigureAwait(false);
        if (info is null || info.Sections.Count == 0) return new(false, Note: $"There is nothing to describe at {Where(position)}. Point at an identifier.");
        string Text(QuickInfoSection section) => ToolInput.Clip(string.Concat(section.Runs.Select(run => run.Text)).Trim(), 4000) ?? "";
        var sections = info.Sections.Select(section => (section.Kind, Text: Text(section))).Where(section => section.Text.Length > 0).ToArray();
        var more = sections.Where(s => s.Kind is not ("Description" or "DocumentationComments")).Select(s => new SymbolInfoSection(s.Kind, s.Text)).Take(12).ToArray();
        return new(true, Empty(string.Join("\n", sections.Where(s => s.Kind == "Description").Select(s => s.Text))), Empty(string.Join("\n", sections.Where(s => s.Kind == "DocumentationComments").Select(s => s.Text))),
            more.Length == 0 ? null : more, info.Tags.Count == 0 ? null : [.. info.Tags.Take(12)]);
    }

    [McpServerTool(Name = "code_rename", Title = "Rename a symbol everywhere", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Renames a symbol and every use of it across the solution, in C# and in XAML. Without apply it changes nothing and returns the plan: the files and how many edits each gets, and warnings such as a name conflict. With apply the IDE shows the user its change review, as for its own rename, and the call waits for their answer: applied is false when they declined. Once accepted, the changed files are saved when the user turned on 'Agents may save open documents', so that your tools read the new text from disk; a file that already had unsaved edits is changed in the editor and left unsaved. Without that setting every changed file is left unsaved in the editor for the user to save. The result lists every file with whether it was saved, and why not when a save failed. The user can take the whole rename back with 'Undo last workspace edit'. Prefer it to editing names by hand: it cannot miss a use or touch a namesake.")]
    public async Task<RenameResult> Rename(
        [Description("The new name: one identifier.")] string newName,
        [Description(PathHelp)] string? path = null, [Description(LineHelp)] int? line = null, [Description(ColumnHelp)] int? column = null, [Description(SymbolHelp)] string? symbol = null,
        [Description("false (the default) returns the plan and changes nothing. true makes the rename.")] bool apply = false,
        CancellationToken cancellationToken = default)
    {
        newName = (newName ?? "").Trim();
        if (!IsIdentifier(newName)) throw new McpException($"'{newName}' is not a name a symbol can have. Give one identifier: letters, digits and underscores, not starting with a digit.");
        var position = await PositionAsync(path, line, column, symbol, cancellationToken).ConfigureAwait(false);
        var rename = await host.RenameAsync(position, newName, apply, options.AllowSaveDocuments, cancellationToken).ConfigureAwait(false);
        var files = rename.Files.OrderByDescending(f => f.Edits).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var unsaved = files.Where(f => rename.Applied && !f.Saved).ToArray();
        var failed = unsaved.Where(f => f.SaveError is not null).ToArray();
        string? note = files.Length == 0 ? "The rename changes nothing: the symbol already has that name, or there is no symbol that can be renamed at that place."
            : !rename.Applied && apply ? "The user declined the rename in the IDE's change review, or the code changed while it was open. Nothing was changed."
            : !rename.Applied ? "This is the plan; nothing was changed. Call again with apply set to true: the user is asked to accept it in the IDE."
            : failed.Length > 0 ? $"The rename was made, but {failed.Length} of the files could not be saved (saveError says why) and hold the change in the editor only. Every file is listed with whether it was saved; editor_read shows their text. Ask the user to save them."
            : unsaved.Length > 0 && !options.AllowSaveDocuments ? $"The rename was made in the editor and left unsaved, because agents may not save the user's documents: {unsaved.Length} of the files on disk still have the old name. editor_read shows the new text; ask the user to save. " + DocumentSaving.Hint
            : unsaved.Length > 0 ? $"The rename was made. {unsaved.Length} of the files had unsaved edits in the editor and hold the change there only, so the file on disk still has the old name: editor_read shows their text; ask the user to save them, or call editor_save_all."
            : "The rename was made and saved. problems_list says whether everything still compiles.";
        return new(rename.Applied, newName, files.Length, files.Sum(f => f.Edits),
            [.. files.Take(200).Select(f => new RenameFile(f.Path, f.Edits, f.Created ? true : null, rename.Applied ? f.Saved : null, f.SaveError))], files.Length > 200,
            rename.Warnings.Count == 0 ? null : [.. rename.Warnings.Take(20).Select(w => ToolInput.Clip(w, 500)!)], note);
    }

    [McpServerTool(Name = "code_format", Title = "Format a file", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Formats a C# or XAML file with the IDE's formatter and the solution's .editorconfig, the same as the IDE's Format document. The file is opened in the editor for it, where the user sees the change, and the document the user was in is brought back to the front. Only whitespace and layout change. The formatted file is saved only when the user turned on 'Agents may save open documents' and it had no unsaved edits before; otherwise it is left unsaved in the editor. When formatting cannot run, the call fails and says why. Use it after writing code so that the file matches the project's style.")]
    public async Task<FormatResult> Format(
        [Description("A .cs or .xaml file: a full path, or one relative to the folder of the open solution.")] string path,
        CancellationToken cancellationToken = default)
    {
        string full = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        string extension = Path.GetExtension(full);
        if (!extension.Equals(".cs", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".xaml", StringComparison.OrdinalIgnoreCase))
            throw new McpException($"Only C# (.cs) and XAML (.xaml) files can be formatted, and {Path.GetFileName(full)} is neither.");
        if (!File.Exists(full)) throw new McpException($"There is no file at {full}.");
        var format = await host.FormatAsync(full, options.AllowSaveDocuments, cancellationToken).ConfigureAwait(false);
        if (format.NotFormatted is { } reason) throw new McpException($"{Path.GetFileName(full)} was not formatted: {reason}");
        return new(full, format.Changed, format.Saved, !format.Changed ? "The file was already formatted."
            : format.Saved ? "The file was formatted and saved."
            : !options.AllowSaveDocuments ? "The file was formatted in the editor and left unsaved, because agents may not save the user's documents. Ask the user to save it. " + DocumentSaving.Hint
            : "The file was formatted in the editor, where it had unsaved edits, and not saved. Ask the user to save it, or call editor_save_all.");
    }

    /// <summary>The place a model means: the one it gave, or the declaration its name stands for when exactly one does.</summary>
    internal async Task<CodePosition> PositionAsync(string? path, int? line, int? column, string? symbol, CancellationToken cancellationToken)
    {
        string? full = string.IsNullOrWhiteSpace(path) ? null : await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        if (line is < 1 || column is < 1) throw new McpException("line and column are 1-based.");
        if (string.IsNullOrWhiteSpace(symbol))
        {
            if (full is null || line is null || column is null)
                throw new McpException("Say which symbol you mean: path, line and column of a place where its name is written (all 1-based), or symbol with its name.");
            return new(full, line.Value, column.Value);
        }
        string name = symbol.Trim();
        int cut = name.IndexOfAny(['(', '<']);
        if (cut > 0) name = name[..cut];
        int dot = name.LastIndexOf('.');
        string simple = name[(dot + 1)..], container = dot > 0 ? name[..dot] : "";
        if (!IsIdentifier(simple)) throw new McpException("symbol is a name such as Checkout, Cart.Checkout or Shop.Orders.Cart.Checkout: no parameters, no spaces.");
        var found = await host.FindSymbolsAsync(simple, 200, cancellationToken).ConfigureAwait(false);
        var named = found.Where(s => s.Name == simple && IsIn(s.Container, container)).ToArray();
        var matching = named.Where(s => (full is null || ToolInput.SamePath(s.Location.Path, full)) && (line is null || s.Location.Line == line)).ToArray();
        if (matching.Length == 1) return new(matching[0].Location.Path, matching[0].Location.Line, matching[0].Location.Column);
        if (matching.Length == 0 && named.Length == 0)
            throw new McpException($"Nothing declared in the open solution is named '{symbol.Trim()}'. studio_find_symbol searches by part of a name. For a symbol from a package or the framework, give path, line and column of a place that uses it.");
        var candidates = matching.Length > 0 ? matching : named;
        var text = new StringBuilder(matching.Length == 0
            ? $"'{symbol.Trim()}' is not declared at the given path or line. It is declared here:"
            : $"'{symbol.Trim()}' names {matching.Length} declarations. Say which one by writing more of its qualified name, or by adding path and line:");
        foreach (var candidate in candidates.Take(12))
            text.Append('\n').Append("- ").Append(candidate.Kind.ToLowerInvariant()).Append(' ').Append(candidate.Container is { Length: > 0 } c ? c + "." : "").Append(candidate.Name)
                .Append(" at ").Append(candidate.Location.Path).Append(':').Append(candidate.Location.Line);
        if (candidates.Length > 12) text.Append($"\n… and {candidates.Length - 12} more.");
        throw new McpException(text.ToString());
    }

    // The container is a display name: Shop.Orders, or Shop.Cache<TKey, TValue> for a generic type.
    private static bool IsIn(string? container, string wanted)
    {
        if (wanted.Length == 0) return true;
        if (container is null) return false;
        int generic = container.IndexOf('<');
        string name = generic < 0 ? container : container[..generic];
        return name.Equals(wanted, StringComparison.Ordinal) || name.EndsWith("." + wanted, StringComparison.Ordinal);
    }

    private static bool IsIdentifier(string name) => name.Length > 0 && (char.IsLetter(name[0]) || name[0] is '_' or '@') && name.Skip(1).All(c => char.IsLetterOrDigit(c) || c == '_');

    private static PlaceList Places(IReadOnlyList<SourceLocation> locations, int most, string? note)
    {
        var places = locations.Take(most).Select(l => new CodePlace(l.Path, l.Line, l.Column, LineText(l), l.ProjectName)).ToArray();
        return new(locations.Count, places, places.Length < locations.Count, note);
    }

    private static string? LineText(SourceLocation location) => ToolInput.Clip(Empty((location.LineText ?? location.DisplayText)?.Trim()), 300);
    private static string Where(CodePosition position) => $"{Path.GetFileName(position.Path)} line {position.Line}, column {position.Column}";
    private static string? Empty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
