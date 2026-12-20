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

    /// <summary>
    /// The single place a save prepares the text. Returns a note for the status bar, or an empty string.
    /// <para>
    /// What a save guarantees: a generated file is written exactly as it is in the editor; nothing inside a string or
    /// character literal, disabled preprocessor text, XML attribute value, comment, CDATA or <c>xml:space="preserve"</c>
    /// content changes (<see cref="SaveWhitespace"/> keeps them); line breaks the user did not type are not converted,
    /// because <c>end_of_line</c> is applied only by Code cleanup; and when the file's literals cannot be read (syntax
    /// errors, an unknown file type, or reading took too long) no trailing whitespace is trimmed and the note says why.
    /// </para>
    /// </summary>
    private async Task<string> PrepareSaveAsync(EditorViewModel editor)
    {
        if (editor.IsReadOnly) return "";
        var state = editor.State;
        var config = _editorConfig.Resolve(state.Path);
        editor.EditorConfig = config;
        var settings = Editor.Formatting;
        bool formatOnSave = settings.FormatsOnSave && (editor.IsCSharp && settings.FormatCSharpOnSave || editor.IsXaml && settings.FormatXamlOnSave);
        bool cleanup = settings.CleanupOnSave && (editor.IsCSharp || editor.IsXaml);
        var rules = SaveRules(state.Extension, config, cleanup);
        if (FormattingEligibility.IsGenerated(state.Path, state.Content, config))
            return formatOnSave || cleanup || !rules.IsNone || config.Charset is not null ? $"{state.Name} is generated code, so it was saved as it is." : "";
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
        var source = state.Content;
        var formatted = formatting.Count == 0 ? source : WhitespaceCleanup.Apply(source, formatting);
        IReadOnlyList<TextReplacement> whitespace = [];
        if (!rules.IsNone)
        {
            var protection = await ReadProtectionAsync(state.Path, formatted, FormatOnSaveTimeout);
            whitespace = SaveWhitespace.Edits(formatted, rules, protection);
            if (rules.IsLimitedBy(protection)) note = JoinNotes(note, $"Trailing whitespace in {state.Name} was left as it is: {protection.Unknown}.");
        }
        // The edits were computed for this text; typing meanwhile wins over them.
        if (state.Content != source) return JoinNotes(note, $"{state.Name} changed while it was being prepared, so it was saved without formatting or whitespace changes.");
        editor.ApplySteps([formatting, whitespace]);
        // Restored by the save if it does not happen, so the document never claims an encoding its file was not written in.
        // An encoding the user chose from the status bar for this file wins over the charset.
        if (!state.EncodingChosen && config.Charset is { } charset && EncodingFor(charset) is { } encoding && !SameEncoding(state.Encoding, encoding)) state.Encoding = encoding;
        return note;
    }

    /// <summary>
    /// The whitespace rules for a save: what the <c>.editorconfig</c> sets wins; otherwise the editor settings and, when the
    /// cleanup profile runs, its own whitespace steps. Markdown keeps trailing spaces unless the <c>.editorconfig</c> says otherwise.
    /// Line breaks are never converted on save; <c>end_of_line</c> only chooses the break a final line break uses in a text
    /// that has none.
    /// </summary>
    private SaveWhitespaceRules SaveRules(string extension, EditorConfigProperties config, bool cleanup)
    {
        var settings = Editor.Formatting;
        bool trim = config.TrimTrailingWhitespace
            ?? (!extension.Equals(".md", StringComparison.OrdinalIgnoreCase) && (Editor.TrimTrailingWhitespace || cleanup && settings.CleanupTrimTrailingWhitespace));
        bool? final = config.InsertFinalNewline ?? (Editor.EnsureFinalNewline || cleanup && settings.CleanupFinalNewline ? true : null);
        return new(trim, final, null, config.EndOfLine);
    }

    /// <summary>Where the text's literals and preserved content are, read off the UI thread; unknown past <paramref name="timeout"/>.</summary>
    private async Task<TextProtection> ReadProtectionAsync(string path, string text, TimeSpan? timeout)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        if (timeout is { } wait) limit.CancelAfter(wait);
        try
        {
            return await Task.Run(() => SaveTextProtection.Read(path, text, CSharpProtectedText.Ranges, limit.Token), limit.Token);
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            return TextProtection.Unreadable($"reading its string literals took longer than {timeout!.Value.TotalSeconds:0} seconds", endIsSafe: false);
        }
    }

    private static string JoinNotes(string first, string second) => first.Length == 0 ? second : first + " " + second;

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
                version = state.Version;
                text = state.Content;
                var ranges = spans?.Select(span => new SourceRange(span.Start, span.Length)).ToArray();
                var result = await _workspace.CleanupDocumentAsync(new(state.Path, version, csharp, ranges), token);
                warnings.AddRange(result.Warnings);
                // The edits are offsets into the worker's copy; as Format document does, they apply only to that exact text.
                if (FormattingResults.EditsFor(result, state.Path, version, text) is not { } accepted)
                    return ([], $"{state.Name} was left unformatted: the language worker's copy of it differs from the editor's text.");
                edits = accepted;
            }
            else
            {
                version = state.Version;
                text = state.Content;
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
