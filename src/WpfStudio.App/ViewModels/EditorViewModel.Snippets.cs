using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

public sealed partial class EditorViewModel
{
    /// <summary>
    /// The XAML Wrap refactoring's request for Surround with: the selection when there is one, else the element at the caret,
    /// with the text, version and resources it is computed for.
    /// </summary>
    internal XamlRefactoringRequest SurroundRequest()
    {
        var text = State.Content;
        var position = Math.Clamp(SelectionLength > 0 ? SelectionStart : State.CaretOffset, 0, text.Length);
        var document = new XamlCompletionRequest(State.Path, text, position, State.Version, XamlProjectPath, CaptureResources().Overlays);
        return SelectionLength > 0 ? new(document, SelectionStart, SelectionLength) : new(document);
    }
}
