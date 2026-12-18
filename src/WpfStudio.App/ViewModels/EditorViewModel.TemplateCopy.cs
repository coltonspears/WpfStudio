using WpfStudio.App.Features.TemplateCopy;
using WpfStudio.Contracts;
using WpfStudio.Core.Xaml.TemplateCopy;

namespace WpfStudio.App.ViewModels;

public sealed partial class EditorViewModel
{
    /// <summary>
    /// "Edit a copy of the template/style" when the caret is on the start tag of one of WPF's own controls. Read on a worker:
    /// it parses the whole file, and Ctrl+. must not wait for that on the UI thread.
    /// </summary>
    private static Task<XamlRefactoringOffer[]> TemplateCopyOffersAsync(XamlRefactoringRequest request, CancellationToken token) => Task.Run(() =>
    {
        if (request.SelectionLength > 0 || TemplateCopyTarget.Find(request.Document.Text, request.Document.Position) is not { } element
            || TemplateCopyExtractor.ControlType(element) is null) return [];
        return new XamlRefactoringOffer[] { new(TemplateCopyKinds.Template, TemplateCopyKinds.TemplateTitle), new(TemplateCopyKinds.Style, TemplateCopyKinds.StyleTitle) };
    }, token);
}
