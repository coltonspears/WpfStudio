using System.Windows.Controls;
using ICSharpCode.AvalonEdit;
using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// What the card beside the list says about an extension's entry: its name, and more once the extension has answered.
/// </summary>
internal sealed class OfferedDetails : ContentControl
{
    private const double MaximumHeight = 280;
    private const double MaximumWidth = 560;

    private readonly ICompletionItem _item;
    private readonly TextEditor _editor;

    /// <summary>
    /// Shows the entry's name.
    /// </summary>
    /// <param name="item">The entry.</param>
    /// <param name="editor">The editor, whose font the card uses.</param>
    public OfferedDetails(ICompletionItem item, TextEditor editor)
    {
        _item = item;
        _editor = editor;
        MaxHeight = MaximumHeight;
        MaxWidth = MaximumWidth;
        ClipToBounds = true;
        Focusable = false;
        Content = HelpContent.ElementOf(item.Text, editor);
    }

    /// <summary>
    /// Asks the extension for more and shows it.
    /// </summary>
    public async Task DescribeAsync()
    {
        if (await _item.DescribeAsync() is { } description)
        {
            Content = HelpContent.ElementOf(description, _editor);
        }
    }
}
