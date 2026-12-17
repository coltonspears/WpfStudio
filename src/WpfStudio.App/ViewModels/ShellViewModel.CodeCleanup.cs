using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Formatting;
using WpfStudio.Core.Text;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Code cleanup: the profile ticked in the settings, run on the active document (Ctrl+K, Ctrl+E) as one undo step, or on
/// every C# file of a project or the solution through the change review. A project or solution run can be cancelled.
/// </summary>
public sealed partial class ShellViewModel
{
    private CancellationTokenSource? _cleanup;

    /// <summary>A project or solution cleanup is computing its edits.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CancelCleanupCommand))] public partial bool IsCleaningUp { get; private set; }

    private CodeCleanupOptions CleanupProfile()
    {
        var settings = Editor.Formatting;
        return new(settings.CleanupFormat, settings.CleanupSortUsings, settings.CleanupRemoveUnusedUsings, settings.CleanupApplyCodeStyle);
    }

    [RelayCommand] private Task CleanupActiveDocumentAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { } editor) { Status = "Open a document to clean it up."; return; }
        await CleanupDocumentAsync(editor);
    });

    /// <summary>Runs the cleanup profile on one open document and applies the result as one undo step.</summary>
    private async Task CleanupDocumentAsync(EditorViewModel editor)
    {
        if (!Documents.Contains(editor)) return;
        if (editor.IsReadOnly) { Status = "This document is read-only."; return; }
        var state = editor.State;
        var config = _editorConfig.Resolve(state.Path);
        editor.EditorConfig = config;
        var profile = CleanupProfile();
        var settings = Editor.Formatting;
        Status = "Cleaning up " + state.Name + "…";
        var (formatting, note) = await ComputeFormattingAsync(editor, config, profile, formatXaml: profile.Format, changedLinesOnly: false, timeout: null);
        if (!Documents.Contains(editor)) return;
        // A generated file keeps its whitespace too; the formatting step already said why it was skipped.
        if (FormattingEligibility.IsGenerated(state.Path, state.Content, config)) { Status = note.Length == 0 ? $"{state.Name} is generated code, so it was left as it is." : note; return; }
        // The whitespace steps of the profile; an .editorconfig that says otherwise wins. Unlike a save, cleanup converts
        // line breaks to the .editorconfig's end_of_line, except inside literals, comments and preserved content.
        var rules = new SaveWhitespaceRules(config.TrimTrailingWhitespace ?? settings.CleanupTrimTrailingWhitespace && state.Extension != ".md",
            config.InsertFinalNewline ?? (settings.CleanupFinalNewline ? true : null), config.EndOfLine, config.EndOfLine);
        var source = state.Content;
        var formatted = formatting.Count == 0 ? source : WhitespaceCleanup.Apply(source, formatting);
        IReadOnlyList<TextReplacement> whitespace = [];
        if (!rules.IsNone)
        {
            var protection = await ReadProtectionAsync(state.Path, formatted, timeout: null);
            whitespace = SaveWhitespace.Edits(formatted, rules, protection);
            if (rules.IsLimitedBy(protection)) note = JoinNotes(note, $"Whitespace and line endings in {state.Name} were left as they are: {protection.Unknown}.");
        }
        if (!Documents.Contains(editor)) return;
        if (state.Content != source) { Status = $"{state.Name} changed while it was being cleaned up, so it was left as it is."; return; }
        var before = state.Content;
        editor.ApplySteps([formatting, whitespace]);
        var changed = state.Content != before;
        Status = (changed ? $"Cleaned up {state.Name}. Ctrl+Z undoes it." : $"{state.Name} is already clean.") + (note.Length == 0 ? "" : " " + note);
    }

    [RelayCommand] private Task CleanupProjectAsync() => GuardAsync(async () =>
    {
        var project = ActiveDocument is { } editor
            ? Workspace?.Projects.FirstOrDefault(project => project.Files.Any(file => file.Path.Equals(editor.State.Path, StringComparison.OrdinalIgnoreCase)))
            : null;
        project ??= StartupProject;
        if (project is null) { Status = "Open a file of the project to clean up, or choose a startup project."; return; }
        await CleanupScopeAsync(project.ProjectPath, $"Code cleanup: {project.Name}");
    });

    [RelayCommand] private Task CleanupSolutionAsync() => GuardAsync(async () =>
    {
        if (Workspace is null) { Status = "Open a solution to clean it up."; return; }
        await CleanupScopeAsync(null, $"Code cleanup: {Path.GetFileName(Workspace.Path)}");
    });

    [RelayCommand(CanExecute = nameof(IsCleaningUp))] private void CancelCleanup() { _cleanup?.Cancel(); }

    /// <summary>
    /// Cleans every C# file of a project (or the solution when <paramref name="projectPath"/> is null) and shows the files
    /// that would change in the change review. Accepted changes to files open in a tab stay in the editor, unsaved, and
    /// Undo last workspace edit takes them back; files that are not open are written to disk, so a large cleanup does not
    /// open a tab for every file.
    /// </summary>
    private async Task CleanupScopeAsync(string? projectPath, string title)
    {
        if (IsCleaningUp) { Status = "A code cleanup is already running. Cancel it first."; return; }
        if (!_workspace.IsConnected) { Status = "Code cleanup needs the language worker. Reload the workspace and try again."; return; }
        var profile = CleanupProfile();
        if (profile.IsEmpty) { Status = "The code cleanup profile has no steps ticked. Choose them in Settings, Files and saving."; return; }
        using var cleanup = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _cleanup = cleanup;
        IsCleaningUp = true;
        Status = title + "… (Cancel code cleanup stops it)";
        WorkspaceEditResult result;
        try
        {
            result = await _workspace.CleanupScopeAsync(new(projectPath, profile), cleanup.Token);
        }
        catch (OperationCanceledException) when (cleanup.IsCancellationRequested && !_lifetime.IsCancellationRequested)
        {
            Status = "Code cleanup cancelled. Nothing was changed.";
            return;
        }
        finally
        {
            _cleanup = null;
            IsCleaningUp = false;
        }
        foreach (var warning in result.Warnings) AppendOutput("Code cleanup: " + warning);
        if (result.Documents.Count == 0) { Status = "Code cleanup found nothing to change." + (result.Warnings.Count == 0 ? "" : " Some files were skipped; see Output."); return; }
        var applied = 0;
        await _verifiedEdits.ReleasingOpenedTargetsAsync(result.Documents.Select(edit => edit.Path), async () =>
        {
            var changes = (await _edits.PrepareAsync(result, _lifetime.Token)).Where(change => change.Before != change.After).ToArray();
            if (changes.Length == 0 || !await PreviewAsync(title, changes, string.Join(Environment.NewLine, result.Warnings.Take(20)))) return;
            bool IsOpen(FileChange change) => Documents.Any(document => document.State.Path.Equals(Path.GetFullPath(change.Path), StringComparison.OrdinalIgnoreCase));
            var open = changes.Where(IsOpen).ToArray();
            if (open.Length != 0) await _edits.ApplyAsync(open, _lifetime.Token);
            foreach (var change in changes.Where(change => !IsOpen(change)))
            {
                if (_store.Find(change.Path) is not { } document || document.Content != change.Before)
                    throw new InvalidOperationException($"{Path.GetFileName(change.Path)} changed after the review. Run the cleanup again.");
                document.Content = change.After;
                await _store.SaveAsync(document, cancellationToken: _lifetime.Token);
                Messenger.Send(new DocumentSavedMessage(document));
            }
            applied = changes.Length;
        });
        if (applied == 0) { Status = "Code cleanup was not applied."; return; }
        XamlAnalysis.RequestKeepingResults();
        Status = $"Code cleanup changed {applied} file{(applied == 1 ? "" : "s")}." + (Documents.Any(document => document.State.IsDirty) ? " Open files keep the changes unsaved." : "");
    }
}
