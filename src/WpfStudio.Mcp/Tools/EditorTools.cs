using System.ComponentModel;
using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using WpfStudio.Core.IO;

namespace WpfStudio.Mcp.Tools;

/// <param name="Dirty">The editor's text has edits that are not on disk.</param>
/// <param name="ChangedOnDisk">The file changed outside the IDE while it has unsaved edits, and the user has not chosen between the two yet.</param>
public sealed record StudioDocument(string Path, bool Dirty, bool ChangedOnDisk);

/// <summary>The selection of the active document. Lines and columns are 1-based; the end is where the selection stops.</summary>
public sealed record StudioSelection(int StartLine, int StartColumn, int EndLine, int EndColumn, string Text);

/// <param name="Documents">The open tabs, in tab order.</param>
/// <param name="ActivePath">The document in front, or null when none is open.</param>
public sealed record StudioEditorState(IReadOnlyList<StudioDocument> Documents, string? ActivePath, int CaretLine, int CaretColumn, StudioSelection? Selection);

public sealed record StudioEditorText(string Text, bool Dirty);

/// <param name="Saved">The documents that were written.</param>
/// <param name="Unsaved">The documents that still have unsaved edits, when a save failed or the user declined one.</param>
public sealed record StudioSaveResult(IReadOnlyList<string> Saved, IReadOnlyList<string> Unsaved);

/// <summary>The IDE's open documents. Every member may be called from any thread.</summary>
public interface IEditorHost
{
    Task<StudioEditorState> GetStateAsync(CancellationToken cancellationToken);
    /// <summary>The text of a document as the editor has it, or null when the file is not open.</summary>
    Task<StudioEditorText?> ReadAsync(string path, CancellationToken cancellationToken);
    Task<StudioSaveResult> SaveAllAsync(CancellationToken cancellationToken);
}

public sealed record EditorDocumentRow(string Path, bool Dirty, bool? ChangedOnDisk = null);

/// <param name="Text">The selected text, cut short when long.</param>
public sealed record EditorSelection(int StartLine, int StartColumn, int EndLine, int EndColumn, int Length, string Text);

/// <param name="Active">The document the user is looking at.</param>
/// <param name="CaretLine">1-based line of the caret in the active document.</param>
public sealed record EditorState(IReadOnlyList<EditorDocumentRow> Documents, int DirtyCount, string? Active = null, int? CaretLine = null, int? CaretColumn = null, EditorSelection? Selection = null, string? Note = null);

/// <param name="Source">editor: the text open in the IDE, with any unsaved edits. disk: the file as saved.</param>
/// <param name="StartLine">1-based number of the first line in <paramref name="Text"/>.</param>
/// <param name="NextStartLine">Where to continue when the text was cut short.</param>
public sealed record EditorText(string Path, string Source, bool UnsavedEdits, int TotalLines, int StartLine, int EndLine, string Text, int? NextStartLine = null, string? Note = null);

public sealed record SaveAllResult(int SavedCount, IReadOnlyList<string> Saved, IReadOnlyList<string>? StillUnsaved = null, string? Note = null);

/// <summary>What the user has open in the editor, with the text that is not saved yet.</summary>
public sealed class EditorToolProvider(IEditorHost host, IStudioHost studio) : IMcpToolProvider
{
    public string Id => "editor";
    public string Title => "Open documents";
    public string Summary => "See which files are open, where the caret and selection are, read a document with its unsaved edits, and save all.";
    public string Instructions =>
        """
        The user edits in the IDE while you edit files on disk. A document that editor_state lists as dirty holds text that is not on disk: read it with editor_read, not from the file, and do not overwrite that file while it is dirty, or the user is asked which version to keep. Saving is the user's: editor_save_all works only when they turned on 'Agents may save open documents' under Settings > Agents; otherwise ask them to save.
        A file you change on disk that is open without unsaved edits is reloaded by the IDE by itself.
        "This", "here" or "the selected code" in what the user says usually means the active document, its caret and its selection: editor_state has them.
        """;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new EditorTools(host, studio, options));
}

internal sealed class EditorTools(IEditorHost host, IStudioHost studio, StudioMcpOptions options)
{
    private const int MostLines = 2000, MostCharacters = 100_000, MostSelection = 8000;
    private const long MostFileBytes = 16 * 1024 * 1024;

    [McpServerTool(Name = "editor_state", Title = "Open documents, caret and selection", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Says what the user has open in the IDE's editor: every open document with its path and whether it has unsaved edits (dirty), which one is in front, the caret's line and column there, and the selection with its text. Use it to learn what the user is looking at or means by 'this', and before editing files to see which ones hold text that is not on disk yet.")]
    public async Task<EditorState> State(CancellationToken cancellationToken)
    {
        var state = await host.GetStateAsync(cancellationToken).ConfigureAwait(false);
        var documents = state.Documents.Take(200).Select(d => new EditorDocumentRow(d.Path, d.Dirty, d.ChangedOnDisk ? true : null)).ToArray();
        int dirty = state.Documents.Count(d => d.Dirty);
        var selection = state.Selection is { Text.Length: > 0 } s
            ? new EditorSelection(s.StartLine, s.StartColumn, s.EndLine, s.EndColumn, s.Text.Length, ToolInput.Clip(s.Text, MostSelection)!) : null;
        string? note = state.Documents.Count == 0 ? "No document is open in the editor."
            : state.Documents.Count > documents.Length ? $"{state.Documents.Count - documents.Length} more documents are open and not listed."
            : dirty > 0 ? "Dirty documents hold edits that are not on disk: editor_read shows their text. Ask the user to save them" + (options.AllowSaveDocuments ? ", or call editor_save_all." : ". " + DocumentSaving.Hint)
            : null;
        return new(documents, dirty, state.ActivePath, state.ActivePath is null ? null : state.CaretLine, state.ActivePath is null ? null : state.CaretColumn, selection, note);
    }

    [McpServerTool(Name = "editor_read", Title = "Read a document as the editor has it", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the text of a file as the IDE's editor has it, unsaved edits included, or the file on disk when it is not open; source says which. Optionally only a range of lines. Long texts are cut at 2000 lines or 100000 characters, with the line to continue from. Use it instead of reading the file yourself when editor_state lists the document as dirty.")]
    public async Task<EditorText> Read(
        [Description("A full path, or one relative to the folder of the open solution.")] string path,
        [Description("1-based first line to return. Omit to start at the top.")] int? startLine = null,
        [Description("1-based last line to return, inclusive. Omit to read to the end.")] int? endLine = null,
        CancellationToken cancellationToken = default)
    {
        if (startLine is < 1 || endLine is < 1) throw new McpException("startLine and endLine are 1-based.");
        if (endLine < startLine) throw new McpException("endLine must not be before startLine.");
        string full = await ToolInput.FilePathAsync(studio, path, cancellationToken).ConfigureAwait(false);
        var open = await host.ReadAsync(full, cancellationToken).ConfigureAwait(false);
        string text;
        if (open is not null) text = open.Text;
        else
        {
            var file = new FileInfo(full);
            if (!file.Exists) throw new McpException($"There is no file at {full}, and no document of that path is open in the editor. editor_state lists the open documents.");
            if (file.Length > MostFileBytes) throw new McpException($"{file.Name} is {file.Length / 1048576.0:N0} MB, too large to return as text.");
            text = await SharedFile.ReadAllTextAsync(full, cancellationToken).ConfigureAwait(false);
        }
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        int first = startLine ?? 1;
        if (first > lines.Length) throw new McpException($"{Path.GetFileName(full)} has {lines.Length} lines; startLine {first} is past its end.");
        int wanted = Math.Min(endLine ?? lines.Length, lines.Length), last = first - 1;
        var result = new StringBuilder();
        while (last < wanted && last - first + 1 < MostLines && (last < first || result.Length + lines[last].Length < MostCharacters))
        {
            if (last >= first) result.Append('\n');
            result.Append(lines[last++]);
        }
        bool cut = last < wanted;
        // One line can be longer than everything allowed, as in a minified file. It is still the line that was asked for.
        string body = result.Length > MostCharacters * 2 ? ToolInput.Clip(result.ToString(), MostCharacters)! : result.ToString();
        return new(full, open is null ? "disk" : "editor", open?.Dirty ?? false, lines.Length, first, last, body, cut ? last + 1 : null,
            cut ? $"Cut after line {last}; call again with startLine {last + 1} for more." : null);
    }

    [McpServerTool(Name = "editor_save_all", Title = "Save all open documents", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Saves every document that has unsaved edits in the IDE's editor, the same as the IDE's Save all, and returns which files were written. It works only when the user turned on 'Agents may save open documents' under Settings > Agents, because saving replaces what was on disk with text the user may not have meant to keep; otherwise it is refused and changes nothing. Use it before you edit files the user has changed in the editor, and before a build you run yourself outside the IDE, so that the disk has what the user sees. When a file also changed on disk, the IDE asks the user which version to keep and this call waits for the answer.")]
    public async Task<SaveAllResult> SaveAll(CancellationToken cancellationToken)
    {
        if (!options.AllowSaveDocuments) throw new McpException("Saving the user's open documents is not allowed, so nothing was saved. Ask the user to save the documents editor_state lists as dirty. " + DocumentSaving.Hint);
        var result = await host.SaveAllAsync(cancellationToken).ConfigureAwait(false);
        string? note = result.Unsaved.Count > 0 ? "Some documents could not be saved, or the user declined: they still hold unsaved edits. The IDE's status bar says why."
            : result.Saved.Count == 0 ? "Nothing had unsaved edits."
            : null;
        return new(result.Saved.Count, [.. result.Saved.Take(200)], result.Unsaved.Count == 0 ? null : [.. result.Unsaved.Take(200)], note);
    }
}
