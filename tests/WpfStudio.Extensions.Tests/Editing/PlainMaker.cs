using ICSharpCode.AvalonEdit;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.GuestEditors;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// Makes editors without a look of their own, and keeps the lists that would open in them.
/// </summary>
internal sealed class PlainMaker : IEditorMaker
{
    /// <summary>
    /// The lists.
    /// </summary>
    public List<CompletionOffer> Offers { get; } = [];

    /// <summary>
    /// Takes an entry of the last list.
    /// </summary>
    public Action<ICompletionItem, string?> Accept { get; private set; } = (_, _) => throw new InvalidOperationException("No list has opened.");

    /// <inheritdoc/>
    public TextEditor Create() => new()
    {
        FontSize = 12
    };

    /// <inheritdoc/>
    public void ShowList(TextEditor editor, CompletionOffer offer, Action<ICompletionItem, string?> accept)
    {
        Offers.Add(offer);
        Accept = accept;
    }
}
