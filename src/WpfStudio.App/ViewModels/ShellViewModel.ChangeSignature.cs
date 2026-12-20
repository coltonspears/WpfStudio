using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Refactoring;
using WpfStudio.App.Features.Documents;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Refactoring;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Change signature (Ctrl+F6) and the member refactorings of the Refactor menu: expression body, block body, invert if and
/// introduce parameter. The language worker computes each edit and the change review applies it; nothing is written without it.
/// </summary>
public sealed partial class ShellViewModel
{
    private const string BodyRefactoringStale = "The document changed while the refactoring was computed. Request it again.";
    private ChangeSignatureFormViewModel? _changeSignatureForm;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<EditorViewModel, EditorViewModel> _bodyRefactoringEditors = new();

    /// <summary>The change signature overlay's form, made when it is first opened.</summary>
    public ChangeSignatureFormViewModel ChangeSignatureForm => _changeSignatureForm ??= new(SubmitChangeSignatureAsync);

    [RelayCommand]
    private Task ChangeSignatureAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsReadOnly: false, IsCSharp: true } editor)
        {
            Status = "Open a C# file and place the caret on a method, constructor, delegate, indexer or local function";
            return;
        }
        await editor.SyncAsync(_lifetime.Token);
        var state = editor.State;
        var version = state.Version;
        var content = state.Content;
        const string progress = "Change signature…";
        Status = progress;
        var request = new ChangeSignatureRequest(state.Path, state.CaretOffset, version);
        var info = await _workspace.GetChangeSignatureAsync(request, _lifetime.Token);
        if (!MemberSourceCurrent(editor, version, content))
        {
            Status = BodyRefactoringStale;
            return;
        }
        ChangeSignatureForm.Open(editor, request, content, info);
        EndProgressStatus(progress);
    });

    /// <summary>The form's Review: a refusal from the worker goes back to the form, which stays open to change the list.</summary>
    private async Task<string?> SubmitChangeSignatureAsync(ChangeSignatureFormViewModel form)
    {
        if (form is not { Editor: { } editor, Request: { } request }) return null;
        if (!MemberSourceCurrent(editor, request.Version, form.Content))
        {
            form.Close();
            Status = BodyRefactoringStale;
            return null;
        }
        WorkspaceEditResult result;
        try
        {
            result = await _workspace.ChangeSignatureAsync(new(request.Path, request.Position, request.Version, form.Edits()), _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            form.Close();
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
        form.Close();
        await GuardAsync(() => ReviewMemberEditAsync(editor, request.Version, form.Content, "Change signature", result));
        return null;
    }

    /// <summary>
    /// A refactoring of the Refactor menu, named by its <see cref="BodyRefactoringKinds"/> kind, or <c>ChangeSignature</c> for the form.
    /// </summary>
    [RelayCommand]
    private Task BodyRefactoringAsync(string? kind) => kind == "ChangeSignature" ? ChangeSignatureCommand.ExecuteAsync(null) : GuardAsync(async () =>
    {
        if (kind is null) return;
        if (ActiveDocument is not { IsReadOnly: false, IsCSharp: true } editor)
        {
            Status = "Open a C# file to use this refactoring";
            return;
        }
        await editor.SyncAsync(_lifetime.Token);
        var state = editor.State;
        var version = state.Version;
        var content = state.Content;
        var title = BodyRefactoringTitle(kind);
        int start = state.CaretOffset, length = 0;
        string? name = null;
        if (kind == BodyRefactoringKinds.IntroduceParameter)
        {
            start = editor.SelectionStart;
            length = editor.SelectionLength;
            if (length == 0 || start < 0 || start + length > content.Length)
            {
                Status = "Select the expression that should become a parameter";
                return;
            }
            name = await _dialogs.PromptAsync(title, "Name of the new parameter:", SignatureText.SuggestName(content.Substring(start, length)));
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            if (SignatureText.NameProblem(name) is { } problem)
            {
                Status = problem;
                return;
            }
            if (!MemberSourceCurrent(editor, version, content))
            {
                Status = BodyRefactoringStale;
                return;
            }
        }
        var progress = title + "…";
        Status = progress;
        var result = await _workspace.RefactorMemberAsync(new(state.Path, version, kind, start, length, name), _lifetime.Token);
        EndProgressStatus(progress);
        await ReviewMemberEditAsync(editor, version, content, title, result);
    });

    private static string BodyRefactoringTitle(string kind) => kind switch
    {
        BodyRefactoringKinds.ExpressionBody => "Use expression body",
        BodyRefactoringKinds.BlockBody => "Use block body",
        BodyRefactoringKinds.InvertIf => "Invert if",
        BodyRefactoringKinds.IntroduceParameter => "Introduce parameter",
        _ => "Refactor"
    };

    /// <summary>The editor still shows the text the refactoring was computed for.</summary>
    private bool MemberSourceCurrent(EditorViewModel editor, long version, string content)
    {
        var state = editor.State;
        return !_disposed && Documents.Contains(editor) && _store.Find(state.Path) == state && !editor.IsReadOnly && editor.IsCSharp
            && state.Version == version && state.Content == content;
    }

    /// <summary>Asks about unloaded projects, then shows the edit in the change review and applies it if accepted and still current.</summary>
    private async Task ReviewMemberEditAsync(EditorViewModel editor, long version, string content, string title, WorkspaceEditResult result)
    {
        if (!MemberSourceCurrent(editor, version, content)) throw new InvalidOperationException(BodyRefactoringStale);
        if (result.Documents.Count == 0)
        {
            Status = title + ": nothing to change" + SymbolWarnings(result.Warnings);
            return;
        }
        if (await ConfirmUnloadedProjectsAsync(title, result) is not { } note) return;
        if (note.Length > 0) result = result with { Warnings = [note, .. result.Warnings] };
        VerifiedEditPipeline.RequireVerifiedTargets(result.Documents, title, "Request it again.");
        foreach (var target in result.Documents.Where(target => target.Edits.Count > 0)) EnsureCodeActionTargetEditable(target.Path);
        IReadOnlyList<FileChange> changes = [];
        var applied = false;
        // Preparing opens every file the edit changes; the ones nobody kept close again when the review is declined.
        await _verifiedEdits.ReleasingOpenedTargetsAsync(result.Documents.Select(target => target.Path), async () =>
        {
            changes = await _edits.PrepareAsync(result, _lifetime.Token);
            var targets = result.Documents.Select(target => _store.Find(target.Path)).OfType<DocumentState>().Select(_verifiedEdits.Remember).ToArray();
            bool Current() => MemberSourceCurrent(editor, version, content) && targets.All(unchanged => unchanged());
            switch (await _verifiedEdits.ReviewAsync(title, changes, string.Join(Environment.NewLine, result.Warnings), Current))
            {
                case VerifiedEditReview.Unchanged:
                    Status = title + ": nothing to change";
                    return;
                case VerifiedEditReview.Declined:
                    Status = title + ": cancelled";
                    return;
                case VerifiedEditReview.StaleBeforeReview or VerifiedEditReview.StaleAfterReview:
                    throw new InvalidOperationException(BodyRefactoringStale);
            }
            await _verifiedEdits.ApplyAsync(changes, Current, _lifetime.Token);
            applied = true;
        });
        if (!applied) return;
        Status = "Applied: " + title;
        // Every changed C# buffer is sent to the worker now, so the next request sees the new signature everywhere.
        foreach (var change in changes.Where(change => change.Before != change.After && Path.GetExtension(change.Path).Equals(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            if (Documents.FirstOrDefault(document => document.State.Path.Equals(change.Path, StringComparison.OrdinalIgnoreCase)) is not { } changed) continue;
            try
            {
                await changed.SyncAsync(_lifetime.Token);
            }
            catch (Exception exception)
            {
                AppendOutput(title + "; language-service refresh: " + exception.Message);
            }
        }
    }

    /// <summary>
    /// The editor's Refactor menu asks for these through its own command; they run on the editor it was opened on. Moving a tab
    /// reports the editor as added again, so each editor is attached once.
    /// </summary>
    private void AttachBodyRefactorings(EditorViewModel editor)
    {
        if (_bodyRefactoringEditors.TryGetValue(editor, out _)) return;
        _bodyRefactoringEditors.Add(editor, editor);
        editor.BodyRefactoringRequested += kind =>
        {
            ActiveDocument = editor;
            BodyRefactoringCommand.ExecuteAsync(kind).Forget(ReportBackgroundFault);
        };
    }
}
