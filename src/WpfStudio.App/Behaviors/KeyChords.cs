using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using WpfStudio.App.Controls;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Two-key shortcuts as Visual Studio has them, which a WPF key binding cannot express: Ctrl+K, then Ctrl+E (or E) runs
/// the bound command. The first key is swallowed and waits for one more key; any other key ends the wait and is handled
/// as usual, so Ctrl+E alone still opens recent files. In a text box, the terminal or a text view other than a code
/// editor, Ctrl+K and Ctrl+E keep their own meaning (Ctrl+K deletes to the end of the line in a shell).
/// </summary>
public static class KeyChords
{
    public static readonly DependencyProperty ControlKControlEProperty = DependencyProperty.RegisterAttached("ControlKControlE", typeof(ICommand), typeof(KeyChords), new PropertyMetadata(null, Changed));
    public static void SetControlKControlE(DependencyObject target, ICommand? value) => target.SetValue(ControlKControlEProperty, value);
    public static ICommand? GetControlKControlE(DependencyObject target) => (ICommand?)target.GetValue(ControlKControlEProperty);

    // Set while Ctrl+K waits for its second key, per element that has the shortcut.
    private static readonly DependencyProperty PendingProperty = DependencyProperty.RegisterAttached("Pending", typeof(bool), typeof(KeyChords), new PropertyMetadata(false));

    private static void Changed(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not UIElement element) return;
        element.PreviewKeyDown -= KeyDown;
        if (args.NewValue is not null) element.PreviewKeyDown += KeyDown;
    }

    private static void KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not UIElement element) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt) return;
        var modifiers = Keyboard.Modifiers;
        if ((bool)element.GetValue(PendingProperty))
        {
            element.SetValue(PendingProperty, false);
            if (key == Key.E && modifiers is ModifierKeys.Control or ModifierKeys.None && GetControlKControlE(element) is { } command)
            {
                e.Handled = true;
                if (command.CanExecute(null)) command.Execute(null);
            }
            return;
        }
        if (key == Key.K && modifiers == ModifierKeys.Control && !e.IsRepeat && MayStartChord(e.OriginalSource as DependencyObject))
        {
            element.SetValue(PendingProperty, true);
            e.Handled = true;
        }
    }

    // A code editor takes the chord; a text box, the terminal and other text views keep the keys for themselves.
    private static bool MayStartChord(DependencyObject? source)
    {
        for (var current = source; current is not null; current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (current is EditorSurface) return true;
            if (current is TextBoxBase or PasswordBox or TextEditor or TerminalSurface) return false;
        }
        return true;
    }
}
