using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.MemberRefactoring;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// C# member refactorings that ask for choices (generate constructor, Equals and GetHashCode, overrides, extract interface, pull
/// members up), from Ctrl+., the light bulb, the Code menu and the command palette. The form asks, the language worker computes
/// the edit, and the change review applies it. Nothing is written without the review.
/// </summary>
public sealed partial class ShellViewModel
{
    private const string MemberRefactoringStale = "The document changed. Run the refactoring again.";
    private MemberChoiceFormViewModel? _memberChoiceForm;

    /// <summary>The overlay form for the members, toggles, name and destination of a member refactoring.</summary>
    public MemberChoiceFormViewModel MemberChoiceForm => _memberChoiceForm ??= new(SubmitMemberRefactoringAsync);

    /// <summary>An editor's quick actions menu opens the form for the member refactoring chosen there.</summary>
    private void ConnectMemberRefactorings(EditorViewModel editor) => editor.MemberRefactoringApplier = (source, result, offer, position) =>
    {
        if (_disposed || !Documents.Contains(source) || source.State.Version != result.Version) throw new InvalidOperationException(MemberRefactoringStale);
        MemberChoiceForm.Open(source, source.State.Path, position, result.Version, result.Offers, offer.Kind);
        return Task.CompletedTask;
    };

    /// <summary>The Code menu's and the palette's entry: the member refactorings at the caret, with <paramref name="kind"/> chosen if it applies.</summary>
    [RelayCommand]
    private Task GenerateMembersAsync(string? kind) => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsReadOnly: false, IsCSharp: true } document)
        {
            Status = "Open a C# source document to use this refactoring";
            return;
        }
        await document.SyncAsync(_lifetime.Token);
        var state = document.State;
        int caret = state.CaretOffset;
        long version = state.Version;
        var result = await _workspace.GetMemberRefactoringsAsync(new(state.Path, caret, version), _lifetime.Token);
        if (result.Version != version || document.State.Version != version || !ReferenceEquals(ActiveDocument, document))
        {
            Status = MemberRefactoringStale;
            return;
        }
        if (result.Offers.Count == 0)
        {
            Status = "No member refactorings here. Put the caret on a type's name or on the declaration of one of its members.";
            return;
        }
        if (kind is not null && result.Offers.All(offer => offer.Kind != kind)) Status = "That refactoring does not apply here; these do.";
        MemberChoiceForm.Open(document, state.Path, caret, version, result.Offers, kind);
    });

    /// <summary>The form's Review changes: a refusal from the worker goes back to the form, which stays open to change the choice.</summary>
    private async Task<string?> SubmitMemberRefactoringAsync(MemberChoiceFormViewModel form)
    {
        if (form is not { Editor: { } editor, Offer: { } offer }) return null;
        if (!MemberRefactoringSourceCurrent(editor, form))
        {
            form.Close();
            Status = MemberRefactoringStale;
            return null;
        }
        WorkspaceEditResult result;
        try
        {
            result = await _workspace.ApplyMemberRefactoringAsync(form.Request(), _lifetime.Token);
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
        var title = offer.Title.TrimEnd('…');
        await GuardAsync(async () =>
        {
            if (await ConfirmUnloadedProjectsAsync(title, result) is not { } note) return;
            if (note.Length > 0) result = result with { Warnings = [note, .. result.Warnings] };
            Status = await ReviewAndApplyAsync(title, result) ? "Applied: " + title : title + ": cancelled";
        });
        return null;
    }

    /// <summary>The editor still shows the text the choices were offered for.</summary>
    private bool MemberRefactoringSourceCurrent(EditorViewModel editor, MemberChoiceFormViewModel form) =>
        !_disposed && Documents.Contains(editor) && !editor.IsReadOnly && editor.State.Version == form.Version
        && Path.GetFullPath(form.Path).Equals(Path.GetFullPath(editor.State.Path), StringComparison.OrdinalIgnoreCase);
}
