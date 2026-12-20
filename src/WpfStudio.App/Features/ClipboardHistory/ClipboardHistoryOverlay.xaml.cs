using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfStudio.App.Features.ClipboardHistory;

/// <summary>
/// The clipboard history picker. Keys that are not commands live here: a number key pastes that entry while nothing is
/// typed, and Delete at the end of the filter forgets the selected entry. When the picker closes, the keyboard goes back
/// to where it was, normally the editor the paste went into.
/// </summary>
public partial class ClipboardHistoryOverlay : UserControl
{
    private IInputElement? _returnFocus;

    public ClipboardHistoryOverlay()
    {
        InitializeComponent();
        Loaded += (_, _) => RememberFocus();
        IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is true)
            {
                RememberFocus();
                return;
            }
            var target = _returnFocus;
            _returnFocus = null;
            if (target is UIElement { IsVisible: true } element)
            {
                element.Focus();
                Keyboard.Focus(element);
            }
        };
    }

    private ClipboardHistoryViewModel? Model => DataContext as ClipboardHistoryViewModel;

    // Before the filter box takes the keyboard: the element that had it is where a paste goes, and where focus returns.
    private void RememberFocus()
    {
        if (Keyboard.FocusedElement is DependencyObject focused && !IsAncestorOf(focused)) _returnFocus = (IInputElement)focused;
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (Model is not { } model || sender is not TextBox box || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Delete && box.SelectionLength == 0 && box.CaretIndex == box.Text.Length && model.HasSelection)
        {
            model.DeleteCommand.Execute(null);
            e.Handled = true;
        }
        else if (box.Text.Length == 0 && Digit(e.Key) is { } number && model.PasteNumber(number)) e.Handled = true;
    }

    private static int? Digit(Key key) => key switch
    {
        >= Key.D1 and <= Key.D9 => key - Key.D0,
        >= Key.NumPad1 and <= Key.NumPad9 => key - Key.NumPad0,
        _ => null,
    };
}
