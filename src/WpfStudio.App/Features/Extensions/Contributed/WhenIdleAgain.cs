using System.Windows;
using System.Windows.Input;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// Runs a command after the user did something, which is when WPF itself asks commands whether they can run.
/// </summary>
public static class WhenIdleAgain
{
    /// <summary>
    /// The command to run.
    /// </summary>
    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(WhenIdleAgain), new PropertyMetadata(null, OnCommandChanged));

    // WPF keeps only a weak reference to who listens, so the element has to keep the listener.
    private static readonly DependencyProperty ListenerProperty =
        DependencyProperty.RegisterAttached("Listener", typeof(EventHandler), typeof(WhenIdleAgain), new PropertyMetadata(null));

    /// <summary>
    /// Gets the command to run.
    /// </summary>
    public static ICommand? GetCommand(DependencyObject element) => (ICommand?)element.GetValue(CommandProperty);

    /// <summary>
    /// Sets the command to run.
    /// </summary>
    public static void SetCommand(DependencyObject element, ICommand? value) => element.SetValue(CommandProperty, value);

    private static void OnCommandChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element.GetValue(ListenerProperty) is EventHandler previous)
        {
            CommandManager.RequerySuggested -= previous;
        }

        if (args.NewValue is not ICommand command)
        {
            element.ClearValue(ListenerProperty);
            return;
        }

        // A hidden row asks nothing of the extensions.
        EventHandler listener = (_, _) =>
        {
            if (element is UIElement { IsVisible: true } && command.CanExecute(null))
            {
                command.Execute(null);
            }
        };
        element.SetValue(ListenerProperty, listener);
        CommandManager.RequerySuggested += listener;
    }
}
