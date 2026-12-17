using System.Windows;
using System.Windows.Input;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Two-key shortcuts as Visual Studio has them, which a WPF key binding cannot express: Ctrl+K, then Ctrl+E (or E) runs
/// the bound command. The first key is swallowed and waits for one more key; any other key ends the wait and is handled
/// as usual, so Ctrl+E alone still opens recent files.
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
        if (key == Key.K && modifiers == ModifierKeys.Control && !e.IsRepeat)
        {
            element.SetValue(PendingProperty, true);
            e.Handled = true;
        }
    }
}
