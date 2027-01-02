using ICSharpCode.AvalonEdit.CodeCompletion;
using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// The list on the screen, as extensions see it.
/// </summary>
/// <param name="window">The list's window.</param>
internal sealed class ShownList(CompletionWindow window) : IShownCompletion
{
    /// <inheritdoc/>
    public ICompletionItem? Selected => (window.CompletionList.SelectedItem as OfferedRow)?.Item;

    /// <inheritdoc/>
    public void Accept() => window.CompletionList.RequestInsertion(EventArgs.Empty);

    /// <inheritdoc/>
    public void Close() => window.Close();
}
