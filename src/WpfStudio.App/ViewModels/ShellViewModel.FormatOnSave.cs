using System.IO;
using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.EditorConfig;
using WpfStudio.Core.Formatting;
using WpfStudio.Core.Text;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// What an explicit save does to a document before it is written: format it (all of it, or only the lines changed since
/// the last save), run the code cleanup profile when asked, then apply the whitespace rules of its <c>.editorconfig</c>
/// and the editor settings, all as one undo step. Formatting never holds up a save for longer than
/// <see cref="FormatOnSaveTimeout"/>: past it the file is saved as it is and the status bar says so.
/// </summary>
public sealed partial class ShellViewModel
{
    internal static readonly TimeSpan FormatOnSaveTimeout = TimeSpan.FromSeconds(2);

    /// <summary>The single place a save prepares the text. Returns a note for the status bar, or an empty string.</summary>
    private async Task<string> PrepareSaveAsync(EditorViewModel editor)
    {
        if (editor.IsReadOnly) return "";
        var state = editor.State;
        var config = _editorConfig.Resolve(state.Path);
        editor.EditorConfig = config;
        var settings = Editor.Formatting;
        bool formatOnSave = settings.FormatsOnSave && (editor.IsCSharp && settings.FormatCSharpOnSave || editor.IsXaml && settings.FormatXamlOnSave);
        bool cleanup = settings.CleanupOnSave && (editor.IsCSharp || editor.IsXaml);
        IReadOnlyList<TextReplacement> formatting = [];
        var note = "";
        if (formatOnSave || cleanup)
        {
            var csharp = new CodeCleanupOptions(Format: formatOnSave || cleanup && settings.CleanupFormat,
                SortUsings: cleanup && settings.CleanupSortUsings, RemoveUnusedUsings: cleanup && settings.CleanupRemoveUnusedUsings,
                ApplyCodeStyle: cleanup && settings.CleanupApplyCodeStyle);
            (formatting, note) = await ComputeFormattingAsync(editor, config, csharp, formatXaml: csharp.Format,
                changedLinesOnly: settings.FormatOnSave == FormatOnSaveMode.ChangedLines, FormatOnSaveTimeout);
        }
        var rules = SaveRules(state.Extension, config, cleanup);
        var formatted = formatting.Count == 0 ? state.Content : WhitespaceCleanup.Apply(state.Content, formatting);
        editor.ApplySteps([formatting, rules.IsNone ? [] : SaveWhitespace.Edits(formatted, rules)]);
        if (config.Charset is { } charset && EncodingFor(charset) is { } encoding && !SameEncoding(state.Encoding, encoding)) state.Encoding = encoding;
        return note;
    }

    /// <summary>
    /// The whitespace rules for a save: what the <c>.editorconfig</c> sets wins; otherwise the editor settings and, when the
    /// cleanup profile runs, its own whitespace steps. Markdown keeps trailing spaces unless the <c>.editorconfig</c> says otherwise.
    /// </summary>
    private SaveWhitespaceRules SaveRules(string extension, EditorConfigProperties config, bool cleanup)
    {
        var settings = Editor.Formatting;
        bool trim = config.TrimTrailingWhitespace
            ?? (!extension.Equals(".md", StringComparison.OrdinalIgnoreCase) && (Editor.TrimTrailingWhitespace || cleanup && settings.CleanupTrimTrailingWhitespace));
        bool? final = config.InsertFinalNewline ?? (Editor.EnsureFinalNewline || cleanup && settings.CleanupFinalNewline ? true : null);
        return new(trim, final, config.EndOfLine);
    }

    /// <summary>
    /// The formatting and cleanup edits for the document's current text, or none and a reason. C# goes to the language
    /// worker, which reads the <c>.editorconfig</c> code-style options itself; XAML is formatted with the document's
    /// indentation. Edits that arrive after the text changed, or after <paramref name="timeout"/>, are dropped.
    /// </summary>
    private async Task<(IReadOnlyList<TextReplacement> Edits, string Note)> ComputeFormattingAsync(EditorViewModel editor, EditorConfigProperties config,
        CodeCleanupOptions csharp, bool formatXaml, bool changedLinesOnly, TimeSpan? timeout)
    {
        var state = editor.State;
        if (FormattingEligibility.SkipReason(state.Path, state.Content, config) is { } skip) return ([], skip);
        if (editor.IsCSharp ? csharp.IsEmpty : !editor.IsXaml || !formatXaml) return ([], "");
        IReadOnlyList<TextSpan>? spans = null;
        if (changedLinesOnly)
        {
            var lines = ChangedLineFormatting.ChangedLines(state.LastSavedText, state.Content);
            spans = ChangedLineFormatting.Spans(state.Content, lines);
            // Nothing changed since the last save, and no cleanup step needs the whole file.
            if (spans.Count == 0 && (!editor.IsCSharp || csharp is { SortUsings: false, RemoveUnusedUsings: false, ApplyCodeStyle: false })) return ([], "");
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        if (timeout is { } wait) limit.CancelAfter(wait);
        var token = limit.Token;
        try
        {
            IReadOnlyList<TextEdit> edits;
            long version;
            string text;
            var warnings = new List<string>();
            if (editor.IsCSharp)
            {
                if (!_workspace.IsConnected) return ([], "C# was not formatted: the language worker is not running.");
                await editor.SyncAsync(token);
                version = state.Version; text = state.Content;
                var ranges = spans?.Select(span => new SourceRange(span.Start, span.Length)).ToArray();
                var result = await _workspace.CleanupDocumentAsync(new(state.Path, version, csharp, ranges), token);
                warnings.AddRange(result.Warnings);
                edits = result.Documents.Count == 1 && result.Documents[0] is { } document && document.Version == version
                    && Path.GetFullPath(document.Path).Equals(state.Path, StringComparison.OrdinalIgnoreCase) ? document.Edits : [];
            }
            else
            {
                version = state.Version; text = state.Content;
                var options = XamlFormattingOptionsFor(editor, config);
                bool useProjectTypes = _workspace.IsConnected && !XamlAnalysis.ProjectReloadRequired && !XamlAnalysis.ProjectTypesPending
                    && await FormattingTypesCurrentAsync(token);
                XamlFormattingResult formatted;
                if (useProjectTypes)
                {
                    var result = await _workspace.FormatXamlAsync(new(state.Path, text, version, editor.XamlProjectPath, options), token);
                    formatted = new(result.Documents.Count == 1, result.Documents.Count == 1 ? result.Documents[0].Edits : [], result.Warnings);
                }
                else
                {
                    // As Format document does: inside a project whose types are unavailable, the spacing of
                    // content that may matter is kept; a loose XAML file uses the known framework content.
                    bool hadProjectContext = Workspace is not null || editor.XamlProjects.Count > 0 || _workspace.IsConnected;
                    var local = hadProjectContext ? options with { UseKnownFrameworkContent = false } : options;
                    formatted = await Task.Run(() => _xamlFormatter.Format(text, options: local, token: token), token);
                }
                warnings.AddRange(formatted.Warnings);
                edits = formatted.Accepted ? formatted.Edits : [];
                if (spans is not null) edits = ChangedLineFormatting.Within(edits, spans);
            }
            if (state.Version != version || state.Content != text) return ([], "The file changed while it was being formatted, so it was left unformatted.");
            foreach (var warning in warnings) AppendOutput("Formatting: " + warning);
            return (edits.Select(edit => new TextReplacement(edit.Start, edit.Length, edit.NewText)).ToArray(), FormattingWarningSummary(warnings));
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested && timeout is not null)
        {
            return ([], $"{state.Name} was saved without formatting: the formatter took longer than {timeout.Value.TotalSeconds:0} seconds.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A save must not fail because formatting could not run.
            AppendOutput("Formatting: " + exception.Message);
            return ([], $"{state.Name} was not formatted: {exception.Message}");
        }
    }

    /// <summary>
    /// Brings the worker up to date with the open buffers and changed files, within <paramref name="token"/>, as Format
    /// document does before it trusts project types: an unsaved C# edit still waiting for its analysis can change which
    /// content is whitespace-significant. False means the types may be stale, and conservative formatting is used.
    /// </summary>
    private async Task<bool> FormattingTypesCurrentAsync(CancellationToken token)
    {
        try
        {
            var synchronized = await _workspace.ReconcileNameProjectionsAsync(OpenLanguageBuffers(), token);
            if (!synchronized.Accepted) return false;
            var refresh = await _workspace.RefreshAllDiskDocumentsAsync(token);
            return refresh.Accepted && !refresh.Truncated && refresh.PendingFiles == 0
                && _workspace.IsConnected && !XamlAnalysis.ProjectReloadRequired && !XamlAnalysis.ProjectTypesPending;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            AppendOutput("Formatting type refresh: " + exception.Message);
            return false;
        }
    }

    /// <summary>XAML formatting with the document's indentation and line endings; the formatter takes 1 to 8 columns.</summary>
    private static XamlFormattingOptions XamlFormattingOptionsFor(EditorViewModel editor, EditorConfigProperties config)
    {
        var indentation = editor.Indentation;
        return new(IndentSize: Math.Clamp(indentation.Size, 1, 8), UseTabs: !indentation.UseSpaces, NewLine: config.EndOfLine);
    }

    private static Encoding? EncodingFor(string charset) => charset switch
    {
        "latin1" => Encoding.Latin1,
        "utf-8" => new UTF8Encoding(false),
        "utf-8-bom" => new UTF8Encoding(true),
        "utf-16le" => new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
        "utf-16be" => new UnicodeEncoding(bigEndian: true, byteOrderMark: true),
        _ => null,
    };

    private static bool SameEncoding(Encoding current, Encoding wanted) =>
        current.CodePage == wanted.CodePage && current.GetPreamble().AsSpan().SequenceEqual(wanted.GetPreamble());
}
