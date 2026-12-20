using System.IO;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.XamlRefactoring;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// XAML refactorings from Ctrl+. and the editor's Refactor menu: the form asks for the choices, the language worker
/// computes the edit, and the change review applies it. Nothing is written without the review.
/// </summary>
public sealed partial class ShellViewModel
{
    private const string XamlRefactoringStale = "The XAML document changed. Press Ctrl+. again.";
    private XamlRefactoringFormViewModel? _xamlRefactoringForm;

    /// <summary>The overlay form for refactorings that need a key, a dictionary, attributes, a container or binding options.</summary>
    public XamlRefactoringFormViewModel XamlRefactoringForm => _xamlRefactoringForm ??= new(SubmitXamlRefactoringAsync);

    Task IDocumentSessionHost.ApplyXamlRefactoringAsync(EditorViewModel editor, XamlRefactoringItem item) => ApplyXamlRefactoringAsync(editor, item);

    private async Task ApplyXamlRefactoringAsync(EditorViewModel editor, XamlRefactoringItem item)
    {
        var offer = item.Offer;
        var request = item.Request with { Kind = offer.Kind };
        if (!XamlRefactoringSourceCurrent(editor, request)) throw new InvalidOperationException(XamlRefactoringStale);
        if (Core.Xaml.TemplateCopy.TemplateCopyKinds.TryParse(offer.Kind, out var copy))
        {
            await OpenTemplateCopyAsync(editor, copy, request.Document.Position);
            return;
        }
        if (Core.Xaml.GridEditorKinds.TryParse(offer.Kind, out var below))
        {
            await GridEditor.OpenAsync(editor, request.Document.Position, below);
            return;
        }
        if (offer.Kind == XamlRefactoringKinds.AddDesignDataContext)
        {
            await DeclareXamlDesignDataAsync(editor, request, offer);
            return;
        }
        if (XamlRepeatedValueKinds.ParseEverywhere(offer.Kind) is { } everywhere)
        {
            await UseXamlResourceEverywhereAsync(everywhere);
            return;
        }
        if (XamlRefactoringFormViewModel.NeedsForm(offer))
        {
            XamlRefactoringForm.Open(editor, request, offer);
            return;
        }
        Status = offer.Title.TrimEnd('…') + "…";
        var result = await _workspace.ApplyXamlRefactoringAsync(request, _lifetime.Token);
        if (result.Error is { } error)
        {
            Status = error;
            return;
        }
        await ReviewXamlRefactoringAsync(editor, request, offer.Title, result);
    }

    /// <summary>The form's Apply: a refusal from the worker goes back to the form, which stays open to change the choice.</summary>
    private async Task<string?> SubmitXamlRefactoringAsync(XamlRefactoringFormViewModel form)
    {
        if (form is not { Editor: { } editor, Request: { } request, Offer: { } offer }) return null;
        if (!XamlRefactoringSourceCurrent(editor, request))
        {
            form.Close();
            Status = XamlRefactoringStale;
            return null;
        }
        XamlRefactoringResult result;
        try
        {
            result = await _workspace.ApplyXamlRefactoringAsync(request with { Choices = form.Choices() }, _lifetime.Token);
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
        if (result.Error is { } error) return error;
        form.Close();
        await GuardAsync(() => ReviewXamlRefactoringAsync(editor, request, offer.Title, result));
        return null;
    }

    /// <summary>The view model the worker matched to this view by name, declared with the designer's own edit.</summary>
    private Task DeclareXamlDesignDataAsync(EditorViewModel editor, XamlRefactoringRequest request, XamlRefactoringOffer offer)
    {
        if (offer.Form?.TypeName is not { Length: > 0 } typeName) return Task.CompletedTask;
        var document = request.Document;
        var proposal = XamlDesignDataEditService.CreateEdit(new(document.Path, document.Text, document.Version, typeName, offer.Form.AssemblyName));
        if (!proposal.Success || proposal.Edit is not { } edit)
        {
            Status = proposal.Error ?? proposal.Explanation;
            return Task.CompletedTask;
        }
        return ReviewXamlRefactoringAsync(editor, request, offer.Title, new(new WorkspaceEditResult([edit], [proposal.Explanation])));
    }

    /// <summary>The editor still shows the text the refactoring was computed for.</summary>
    private bool XamlRefactoringSourceCurrent(EditorViewModel editor, XamlRefactoringRequest request)
    {
        var state = editor.State;
        return !_disposed && Documents.Contains(editor) && _store.Find(state.Path) == state && !editor.IsReadOnly && editor.IsXaml
            && state.Version == request.Document.Version && state.Content == request.Document.Text
            && Path.GetFullPath(request.Document.Path).Equals(state.Path, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ReviewXamlRefactoringAsync(EditorViewModel editor, XamlRefactoringRequest request, string title, XamlRefactoringResult result)
    {
        title = title.TrimEnd('…');
        if (result.Edit is not { Documents.Count: > 0 } edit)
        {
            Status = "This refactoring would change nothing here.";
            return;
        }
        VerifiedEditPipeline.RequireVerifiedTargets(edit.Documents, "The refactoring", "Press Ctrl+. again.");
        foreach (var target in edit.Documents) EnsureCodeActionTargetEditable(target.Path);
        IReadOnlyList<FileChange> changes = [];
        var applied = false;
        // Preparing opens the dictionaries and view models it changes; the ones nobody kept close again when the review is declined.
        await _verifiedEdits.ReleasingOpenedTargetsAsync(edit.Documents.Select(target => target.Path), async () =>
        {
            changes = await _edits.PrepareAsync(edit, _lifetime.Token);
            var targets = edit.Documents.Select(target => _store.Find(target.Path)).OfType<DocumentState>().Select(_verifiedEdits.Remember).ToArray();
            bool Current() => XamlRefactoringSourceCurrent(editor, request) && targets.All(unchanged => unchanged());
            switch (await _verifiedEdits.ReviewAsync(title, changes, string.Join(Environment.NewLine, edit.Warnings), Current))
            {
                case VerifiedEditReview.Unchanged:
                    Status = "This refactoring would change nothing here.";
                    return;
                case VerifiedEditReview.Declined:
                    Status = title + ": cancelled";
                    return;
                case VerifiedEditReview.StaleBeforeReview or VerifiedEditReview.StaleAfterReview:
                    throw new InvalidOperationException(XamlRefactoringStale);
            }
            await _verifiedEdits.ApplyAsync(changes, Current, _lifetime.Token);
            applied = true;
        });
        if (!applied) return;
        Status = "Applied: " + title;
        // A created property or command opens where its name is, ready to be filled in.
        if (result.Open is { } open) await NavigateAsync(open.Path, open.Line, open.Column);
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
}
