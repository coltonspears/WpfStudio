using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.XamlAnalysis;
using WpfStudio.Contracts;
using WpfStudio.Core.Formatting;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.Extensibility.Languages;

namespace WpfStudio.App.ViewModels;

public sealed partial class ShellViewModel
{
    private Func<bool> CaptureFormattingContext(EditorViewModel editor, bool usesSemanticContext)
    {
        var state = editor.State;
        var version = state.Version;
        var text = state.Content;
        var selectionRevision = editor.SelectionRevision;
        var projectRevision = editor.XamlProjectRevision;
        var workspace = Workspace;
        var configuration = Configuration;
        var semanticRevision = Volatile.Read(ref _symbolSemanticRevision);
        var sourceEpoch = XamlAnalysis.SourceEpoch;
        var connected = _workspace.IsConnected;
        return () => !_disposed && ReferenceEquals(ActiveDocument, editor) && Documents.Contains(editor)
            && ReferenceEquals(_store.Find(state.Path), state) && !editor.IsReadOnly
            && state.Version == version && state.Content == text && editor.SelectionRevision == selectionRevision
            && editor.XamlProjectRevision == projectRevision && ReferenceEquals(Workspace, workspace) && Configuration == configuration
            && (!usesSemanticContext || !XamlAnalysis.ProjectReloadRequired && !XamlAnalysis.ProjectTypesPending
                && connected == _workspace.IsConnected && semanticRevision == Volatile.Read(ref _symbolSemanticRevision)
                && sourceEpoch == XamlAnalysis.SourceEpoch);
    }

    /// <summary>Formats the lines the selection touches, or the caret's line, and leaves the rest of the file as it is.</summary>
    [RelayCommand]
    private Task FormatSelectionAsync() => GuardAsync(() => FormatActiveDocumentAsync(selectionOnly: true));

    private async Task FormatActiveDocumentAsync(bool selectionOnly = false)
    {
        if (ActiveDocument is not { } editor) return;
        if (editor.IsReadOnly) { Status = "This document is read-only."; return; }
        var command = selectionOnly ? CodeCommand.FormatSelection : CodeCommand.FormatDocument;
        if (editor.RunsInExtension(command))
        {
            return;
        }

        if (!editor.IsXaml && !editor.IsCSharp)
        {
            await OfferedCode.FormatAsync(editor, command);

            return;
        }

        EnsureCodeActionTargetEditable(editor.State.Path);
        if (editor.IsCSharp)
        {
            if (!_workspace.IsConnected) { Status = WhyNoWorker("C# formatting is unavailable while the language worker is disconnected."); return; }
            var current = CaptureFormattingContext(editor, usesSemanticContext: false);
            await editor.SyncAsync(_lifetime.Token);
            await _dispatcher.InvokeAsync(() => { }, _lifetime.Token);
            if (!current()) throw new InvalidOperationException("The document or selection changed. Request formatting again.");
            var (path, version) = (editor.State.Path, editor.State.Version);
            var range = ChangedLineFormatting.Spans(editor.State.Content, [SelectedLines(editor)]).FirstOrDefault();
            await FormatEditorAsync(editor, token => selectionOnly
                ? _workspace.FormatRangeAsync(new(path, version, new(range.Start, range.End - range.Start)), token)
                : _workspace.FormatDocumentAsync(new(path, version), token), usesSemanticContext: true, selectionOnly);
            return;
        }
        var inputsCurrent = CaptureFormattingContext(editor, usesSemanticContext: false);
        bool hadProjectContext = Workspace is not null || editor.XamlProjects.Count > 0 || _workspace.IsConnected;
        bool useProjectTypes = _workspace.IsConnected && !XamlAnalysis.ProjectReloadRequired && !XamlAnalysis.ProjectTypesPending;
        string? fallbackReason = useProjectTypes ? null : "Project types are unavailable; conservative XAML formatting was used.";
        if (useProjectTypes)
        {
            try { await SynchronizeSymbolBuffersAsync(editor); }
            catch (OperationCanceledException) { throw; }
            catch (Exception exception)
            {
                if (!inputsCurrent()) throw new InvalidOperationException("The document or formatting context changed. Request formatting again.");
                useProjectTypes = false;
                fallbackReason = "Project types could not be refreshed; conservative XAML formatting was used.";
                AppendOutput("Formatting type refresh: " + exception.Message);
            }
        }
        if (!inputsCurrent()) throw new InvalidOperationException("The document or formatting context changed. Request formatting again.");
        if (useProjectTypes && (!_workspace.IsConnected || XamlAnalysis.ProjectReloadRequired || XamlAnalysis.ProjectTypesPending))
        {
            useProjectTypes = false;
            fallbackReason = "Project types are unavailable; conservative XAML formatting was used.";
        }
        // Indentation and line endings follow the document's .editorconfig, as the Tab key does.
        var options = XamlFormattingOptionsFor(editor, _editorConfig.Resolve(editor.State.Path));
        if (!useProjectTypes && hadProjectContext)
        {
            options = options with { UseKnownFrameworkContent = false };
            fallbackReason = "Project content metadata unavailable; content spacing preserved.";
        }
        var xamlRequest = new XamlFormattingRequest(editor.State.Path, editor.State.Content, editor.State.Version, editor.XamlProjectPath, options);
        // The whole page is laid out either way, since a line's indentation follows from what it is in. Of a selection only its own lines change.
        var lines = selectionOnly ? ChangedLineFormatting.Spans(editor.State.Content, [SelectedLines(editor)]) : null;
        if (useProjectTypes)
            await FormatEditorAsync(editor, async token => Within(lines, await _workspace.FormatXamlAsync(xamlRequest, token)), usesSemanticContext: true, selectionOnly);
        else
            await FormatEditorAsync(editor, token => Task.Run(() =>
            {
                var result = _xamlFormatter.Format(xamlRequest.Text, options: xamlRequest.Options, token: token);
                return Within(lines, new WorkspaceEditResult(result.Accepted
                    ? [new DocumentEdits(xamlRequest.Path, xamlRequest.Version, result.Edits, ProjectXamlAnalysisCoordinator.TextHash(xamlRequest.Text))] : [],
                    fallbackReason is null ? result.Warnings : result.Accepted
                        ? [fallbackReason, .. result.Warnings] : [.. result.Warnings, fallbackReason]));
            }, token), selectionOnly: selectionOnly);
    }

    /// <summary>The lines the selection touches, or the caret's. A selection that ends at the start of a line does not touch it.</summary>
    internal static (int First, int Last) SelectedLines(EditorViewModel editor)
    {
        var text = editor.State.Content;
        bool selects = editor.SelectionLength > 0;
        int start = Math.Clamp(selects ? editor.SelectionStart : editor.State.CaretOffset, 0, text.Length);
        int end = Math.Clamp(start + (selects ? editor.SelectionLength : 0), start, text.Length);
        int first = 1 + text.AsSpan(0, start).Count('\n');
        int last = first + text.AsSpan(start, end - start).Count('\n');
        return (first, last > first && text[end - 1] == '\n' ? last - 1 : last);
    }

    private static WorkspaceEditResult Within(IReadOnlyList<TextSpan>? lines, WorkspaceEditResult result) => lines is null ? result : result with
    {
        Documents = [.. result.Documents.Select(document => document with { Edits = ChangedLineFormatting.Within(document.Edits, lines) })]
    };

    internal async Task FormatEditorAsync(EditorViewModel editor, Func<CancellationToken, Task<WorkspaceEditResult>> formatter,
        bool usesSemanticContext = false, bool selectionOnly = false)
    {
        var current = CaptureFormattingContext(editor, usesSemanticContext);
        var state = editor.State;
        int caret = state.CaretOffset, start = editor.SelectionStart, length = editor.SelectionLength;
        if (!current()) throw new InvalidOperationException("The formatting context changed. Request formatting again.");
        EnsureCodeActionTargetEditable(state.Path);
        var result = await formatter(_lifetime.Token);
        if (!current()) throw new InvalidOperationException("The document or formatting context changed. Request formatting again.");
        var warnings = FormattingWarningSummary(result.Warnings);
        if (result.Documents.Count == 0)
        {
            Status = warnings.Length == 0 ? "No formatting changes required." : "Formatting skipped: " + warnings;
            foreach (var warning in result.Warnings) AppendOutput("Formatting: " + warning);
            return;
        }
        if (result.Documents.Count != 1 || result.Documents[0] is not { } edit
            || !Path.GetFullPath(edit.Path).Equals(state.Path, StringComparison.OrdinalIgnoreCase)
            || edit.Version != state.Version || string.IsNullOrEmpty(edit.ExpectedTextHash))
            throw new InvalidOperationException("Formatting returned an unverified document snapshot. Request formatting again.");
        var changes = await _edits.PrepareAsync(result, _lifetime.Token);
        bool CanApply()
        {
            if (!current()) return false;
            EnsureCodeActionTargetEditable(state.Path);
            return true;
        }
        // Map original positions through the formatter's minimal edits before
        // applying. Buffer synchronization may update the editor selection.
        int mappedCaret = MapFormattingOffset(caret, edit.Edits, rightAffinity: true);
        int mappedStart = length == 0 ? mappedCaret : MapFormattingOffset(start, edit.Edits, rightAffinity: true);
        int mappedEnd = length == 0 ? mappedCaret : MapFormattingOffset(start + length, edit.Edits, rightAffinity: false);
        await _verifiedEdits.ApplyAsync(changes, CanApply, _lifetime.Token);
        if (changes.Any(change => change.Before != change.After))
        {
            editor.RestoreSelection(mappedCaret, mappedStart, Math.Max(0, mappedEnd - mappedStart));
            Status = selectionOnly ? "Selected lines formatted." : "Document formatted. Changes are in the editor buffer.";
        }
        else Status = selectionOnly ? "The selected lines are already formatted." : "Document is already formatted.";
        if (warnings.Length != 0) Status += " " + warnings;
        foreach (var warning in result.Warnings) AppendOutput("Formatting: " + warning);
    }

    private static string FormattingWarningSummary(IReadOnlyList<string> warnings)
    {
        if (warnings.Count == 0) return "";
        string first = warnings[0];
        return (first.Length > 160 ? first[..160] + "…" : first)
            + (first.Length > 160 || warnings.Count > 1 ? " See Output for details." : "");
    }

    private static int MapFormattingOffset(int offset, IReadOnlyList<TextEdit> edits, bool rightAffinity)
    {
        int shift = 0;
        foreach (var edit in edits.OrderBy(edit => edit.Start))
        {
            if (offset < edit.Start || offset == edit.Start && edit.Length == 0 && !rightAffinity) break;
            if (offset >= edit.Start + edit.Length)
            {
                shift += edit.NewText.Length - edit.Length;
                continue;
            }
            return edit.Start + shift + Math.Min(offset - edit.Start, edit.NewText.Length);
        }
        return offset + shift;
    }
}
