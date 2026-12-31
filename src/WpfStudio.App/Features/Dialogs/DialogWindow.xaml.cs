using System.Windows;

namespace WpfStudio.App.Features.Dialogs;

/// <summary>
/// The window of a <see cref="DialogViewModel"/>. It looks like the cards that open inside the main window, and is a window of its
/// own because the caller waits for the answer.
/// </summary>
public sealed partial class DialogWindow : Window
{
    /// <summary>
    /// Creates the window. Its <see cref="FrameworkElement.DataContext"/> is the dialog.
    /// </summary>
    public DialogWindow()
    {
        InitializeComponent();
    }
}
