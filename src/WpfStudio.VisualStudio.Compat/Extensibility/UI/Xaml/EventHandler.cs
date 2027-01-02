using System.Reflection;
using System.Windows;
using System.Windows.Input;

namespace Microsoft.VisualStudio.Extensibility.UI.Xaml;

/// <summary>
/// Runs a command when something happens to an element.
/// </summary>
public class EventHandler : Freezable
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(EventHandler));

    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(nameof(CommandParameter), typeof(object), typeof(EventHandler));

    public static readonly DependencyProperty CounterTargetProperty = DependencyProperty.Register(nameof(CounterTarget), typeof(object), typeof(EventHandler));

    public string Event { get; set; }

    public bool Handled { get; set; }

    public ICommand Command
    {
        get => (ICommand)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public object CounterTarget
    {
        get => GetValue(CounterTargetProperty);
        set => SetValue(CounterTargetProperty, value);
    }

    internal void Attach(FrameworkElement element)
    {
        var happening = element.GetType().GetEvent(Event ?? "") ?? throw new InvalidOperationException($"{element.GetType().Name} has no event {Event}.");
        var method = typeof(EventHandler).GetMethod(nameof(OnHappened), BindingFlags.Instance | BindingFlags.NonPublic);
        happening.AddEventHandler(element, Delegate.CreateDelegate(happening.EventHandlerType, this, method));
    }

    /// <inheritdoc/>
    protected override Freezable CreateInstanceCore() => new EventHandler();

    private void OnHappened(object sender, EventArgs e)
    {
        if (Command is not { } command || !command.CanExecute(CommandParameter))
        {
            return;
        }

        // A source that names itself means the element, as it is written at the element.
        if (command is AsyncCommand running && (CounterTarget is EventHandler ? sender : CounterTarget ?? sender) is DependencyObject target)
        {
            ExtensibilityUICommands.SetRunningCommandsCount(target, running.RunningCommandsCount);
        }

        command.Execute(CommandParameter);
        if (Handled && e is RoutedEventArgs routed)
        {
            routed.Handled = true;
        }
    }
}
