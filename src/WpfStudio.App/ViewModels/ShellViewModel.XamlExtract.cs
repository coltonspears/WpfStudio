using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Documents;
using WpfStudio.App.Features.XamlExtract;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// WPF > Extract to UserControl: the worker plans the extraction of the element at the caret, the form takes the name and folder,
/// the worker computes the two new files and the edit to the view, and the change review applies them as one change.
/// </summary>
public sealed partial class ShellViewModel
{
    private const string XamlExtractStale = "The XAML document changed. Extract to UserControl again.";
    private XamlExtractViewModel? _xamlExtract;

    /// <summary>The form, built the first time it is used.</summary>
    public XamlExtractViewModel XamlExtract => _xamlExtract ??= new(SubmitXamlExtractAsync, place => GuardAsync(() => NavigateAsync(place.Path, place.Line, place.Column)));

    /// <summary>Plans the extraction of the element at the caret, or of the one element the selection covers, and opens the form.</summary>
    [RelayCommand]
    private Task ExtractUserControlAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsXaml: true } editor)
        {
            Status = "Open a XAML view and put the caret on the element to extract to a UserControl.";
            return;
        }
        if (editor.IsReadOnly)
        {
            Status = "This XAML document is read-only, so nothing can be extracted from it.";
            return;
        }
        var state = editor.State;
        var document = new XamlCompletionRequest(state.Path, state.Content, Math.Clamp(state.CaretOffset, 0, state.Content.Length), state.Version, editor.XamlProjectPath);
        var request = new XamlExtractRequest(document, editor.SelectionLength > 0 ? editor.SelectionStart : 0, Math.Max(0, editor.SelectionLength));
        Status = "Reading the element to extract…";
        var plan = await _workspace.PlanXamlExtractAsync(request, _lifetime.Token);
        if (plan.Error is { } error)
        {
            Status = error;
            return;
        }
        if (!XamlExtractSourceCurrent(editor, document))
        {
            Status = XamlExtractStale;
            return;
        }
        Status = "";
        XamlExtract.Open(editor, request, plan);
    });

    /// <summary>The form's Review changes: a refusal from the worker goes back to the form, which stays open to change the choice.</summary>
    private async Task<string?> SubmitXamlExtractAsync(XamlExtractViewModel form)
    {
        if (form is not { Editor: { } editor, Request: { } request }) return null;
        if (!XamlExtractSourceCurrent(editor, request.Document))
        {
            form.Close();
            Status = XamlExtractStale;
            return null;
        }
        XamlRefactoringResult result;
        try
        {
            result = await _workspace.ExtractXamlAsync(request with { Name = form.Name.Trim(), Folder = form.Folder?.Path, CopyResources = form.CopyResources && form.HasResources }, _lifetime.Token);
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
        await GuardAsync(() => ReviewXamlExtractAsync(editor, request, form.Title, result));
        return null;
    }

    /// <summary>The editor still shows the text the extraction was planned for.</summary>
    private bool XamlExtractSourceCurrent(EditorViewModel editor, XamlCompletionRequest document)
    {
        var state = editor.State;
        return !_disposed && Documents.Contains(editor) && _store.Find(state.Path) == state && !editor.IsReadOnly && editor.IsXaml
            && state.Version == document.Version && state.Content == document.Text
            && Path.GetFullPath(document.Path).Equals(state.Path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Shows the new files and the edits in one review and applies them as one change: the view's edit is one undo step, and the
    /// new files are buffers until they are saved. Nothing is applied when the view, a target, or a new file's place changed meanwhile.
    /// </summary>
    private async Task ReviewXamlExtractAsync(EditorViewModel editor, XamlExtractRequest request, string title, XamlRefactoringResult result)
    {
        if (result.Edit is not { Documents.Count: > 0 } edit)
        {
            Status = "Extracting would change nothing here.";
            return;
        }
        VerifiedEditPipeline.RequireVerifiedTargets(edit.Documents, "The extraction", "Extract to UserControl again.");
        var existing = edit.Documents.Where(target => !target.Create).ToArray();
        var created = edit.Documents.Where(target => target.Create).Select(target => Path.GetFullPath(target.Path)).ToArray();
        foreach (var target in edit.Documents) EnsureCodeActionTargetEditable(target.Path);
        var applied = false;
        await _verifiedEdits.ReleasingOpenedTargetsAsync(existing.Select(target => target.Path), async () =>
        {
            var changes = await _edits.PrepareAsync(edit, _lifetime.Token);
            var targets = existing.Select(target => _store.Find(target.Path)).OfType<DocumentState>().Select(_verifiedEdits.Remember).ToArray();
            bool Current() => XamlExtractSourceCurrent(editor, request.Document) && targets.All(unchanged => unchanged())
                && created.All(path => _store.Find(path) is null && !File.Exists(path));
            switch (await _verifiedEdits.ReviewAsync(title, changes, string.Join(Environment.NewLine, edit.Warnings), Current))
            {
                case VerifiedEditReview.Unchanged:
                    Status = "Extracting would change nothing here.";
                    return;
                case VerifiedEditReview.Declined:
                    Status = title + ": cancelled";
                    return;
                case VerifiedEditReview.StaleBeforeReview or VerifiedEditReview.StaleAfterReview:
                    throw new InvalidOperationException(XamlExtractStale);
            }
            await _verifiedEdits.ApplyAsync(changes, Current, _lifetime.Token);
            applied = true;
        });
        if (!applied) return;
        // The new files opened as tabs; the view, where the element was, stays in front.
        AddDocument(editor.State);
        Status = $"Extracted to {Path.GetFileName(created.FirstOrDefault() ?? "")}. Save all to write the new files.";
    }
}
