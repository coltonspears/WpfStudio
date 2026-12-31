using System.Windows.Controls;

namespace WpfStudio.App.Features.Dialogs;

/// <summary>
/// The picture beside a dialog's text, for its <see cref="DialogViewModel.Kind"/>.
/// </summary>
public sealed partial class DialogPicture : UserControl
{
    /// <summary>
    /// Creates the picture.
    /// </summary>
    public DialogPicture()
    {
        InitializeComponent();
    }
}
