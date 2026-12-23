using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace WpfStudio.App.Features.Git;

/// <summary>What the status bar's branch button opens. The keyboard starts in the box, and Down goes from there into the list.</summary>
public partial class BranchStatusView : UserControl
{
    public BranchStatusView()
    {
        InitializeComponent();
        // Raised each time the popup opens. The focus waits until the popup's window has the keyboard; set earlier it would be lost to it.
        Loaded += (_, _) => _ = Dispatcher.BeginInvoke(FocusFirst, DispatcherPriority.Input);
    }

    private void FocusFirst()
    {
        if (BranchText.IsVisible) Keyboard.Focus(BranchText);
        else MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private void TextKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Down || BranchList.Items.Count == 0) return;
        if (BranchList.SelectedIndex < 0) BranchList.SelectedIndex = 0;
        BranchList.ScrollIntoView(BranchList.SelectedItem);
        BranchList.UpdateLayout();
        (BranchList.ItemContainerGenerator.ContainerFromItem(BranchList.SelectedItem) as UIElement)?.Focus();
        args.Handled = true;
    }
}
