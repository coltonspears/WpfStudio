using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>A XAML refactoring offered at the caret or selection, with the snapshot it was offered for.</summary>
public sealed record XamlRefactoringItem(XamlRefactoringOffer Offer, XamlRefactoringRequest Request, IAsyncRelayCommand<XamlRefactoringItem?> ApplyCommand)
{
    public string Title => Offer.Title;
}

public sealed partial class EditorViewModel
{
    /// <summary>Extract, wrap, convert and create-member refactorings for the XAML at the caret, listed after the quick fixes.</summary>
    public ObservableCollection<XamlRefactoringItem> XamlRefactorings { get; } = [];
    /// <summary>The shell asks for the refactoring's choices, has the worker compute it, and opens the change review.</summary>
    public Func<EditorViewModel, XamlRefactoringItem, Task>? XamlRefactoringApplier { get; init; }

    /// <summary>
    /// The request the refactorings are listed for: the selection when it holds <paramref name="offset"/>, so that
    /// selected siblings can be wrapped together, otherwise the caret alone.
    /// </summary>
    private XamlRefactoringRequest XamlRefactoringRequestAt(XamlCompletionRequest document, int offset) =>
        SelectionLength > 0 && offset >= SelectionStart && offset <= SelectionStart + SelectionLength
            ? new(document, SelectionStart, SelectionLength)
            : new(document);

    /// <summary>
    /// Lists the refactorings, or none when the worker cannot. A failure here must not hide the quick fixes listed
    /// beside them, so it is reported and swallowed.
    /// </summary>
    private async Task<IReadOnlyList<XamlRefactoringOffer>> FetchXamlRefactoringsAsync(XamlRefactoringRequest request, CancellationToken token)
    {
        try
        {
            return [.. await _workspace.GetXamlRefactoringsAsync(request, token), .. await TemplateCopyOffersAsync(request, token), .. await GridEditorOffersAsync(request, token)];
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _report("XAML refactorings: " + ex.Message);
            return [];
        }
    }

    private void ShowXamlRefactorings(XamlRefactoringRequest request, IReadOnlyList<XamlRefactoringOffer> offers)
    {
        foreach (var offer in offers) XamlRefactorings.Add(new(offer, request, ApplyXamlRefactoringCommand));
    }

    [RelayCommand]
    private async Task ApplyXamlRefactoringAsync(XamlRefactoringItem? item)
    {
        if (item is null || _disposed || IsReadOnly || !_workspace.IsConnected || item.Request.Document.Version != State.Version
            || !XamlRefactorings.Contains(item))
        {
            ClearQuickFixes();
            LanguageStatus = "The document changed. Press Ctrl+. again.";
            return;
        }
        try
        {
            if (XamlRefactoringApplier is { } apply) await apply(this, item);
        }
        catch (Exception ex)
        {
            LanguageStatus = ex.Message;
            _report(ex.Message);
        }
        finally
        {
            ClearQuickFixes();
        }
    }
}
