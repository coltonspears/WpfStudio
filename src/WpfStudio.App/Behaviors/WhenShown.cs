using System.Windows;
using System.Windows.Input;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Runs a command each time an element comes into view, for what is read only when somebody looks at it.
/// </summary>
public static class WhenShown
{
    /// <summary>
    /// The command that runs when the element comes into view.
    /// </summary>
    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(WhenShown), new PropertyMetadata(null, OnCommandChanged));

    /// <summary>
    /// Gets the command that runs when the element comes into view.
    /// </summary>
    public static ICommand? GetCommand(DependencyObject element) => (ICommand?)element.GetValue(CommandProperty);

    /// <summary>
    /// Sets the command that runs when the element comes into view.
    /// </summary>
    public static void SetCommand(DependencyObject element, ICommand? value) => element.SetValue(CommandProperty, value);

    private static void OnCommandChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not UIElement element)
        {
            return;
        }

        element.IsVisibleChanged -= OnIsVisibleChanged;
        if (args.NewValue is not null)
        {
            element.IsVisibleChanged += OnIsVisibleChanged;
            Run(element);
        }
    }

    private static void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs args) => Run((UIElement)sender);

    private static void Run(UIElement element)
    {
        if (element.IsVisible && GetCommand(element) is { } command && command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}
