using System.Windows;

namespace Microsoft.VisualStudio.Extensibility.UI.Xaml;

/// <summary>
/// Connects the events of elements with commands.
/// </summary>
public static class ExtensibilityUICommands
{
    private static readonly RunningCount s_none = new();

    public static readonly DependencyProperty EventHandlersProperty =
        DependencyProperty.RegisterAttached("EventHandlers", typeof(EventHandlerCollection), typeof(ExtensibilityUICommands), new PropertyMetadata(null, OnEventHandlersChanged));

    public static readonly DependencyProperty RunningCommandsCountProperty =
        DependencyProperty.RegisterAttached("RunningCommandsCount", typeof(RunningCount), typeof(ExtensibilityUICommands), new PropertyMetadata(s_none));

    public static EventHandlerCollection GetEventHandlers(DependencyObject element) => (EventHandlerCollection)element.GetValue(EventHandlersProperty);

    public static void SetEventHandlers(DependencyObject element, EventHandlerCollection value) => element.SetValue(EventHandlersProperty, value);

    public static RunningCount GetRunningCommandsCount(DependencyObject element) => (RunningCount)element.GetValue(RunningCommandsCountProperty);

    public static void SetRunningCommandsCount(DependencyObject element, RunningCount value) => element.SetValue(RunningCommandsCountProperty, value);

    private static void OnEventHandlersChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not EventHandlerCollection handlers)
        {
            return;
        }

        foreach (var handler in handlers)
        {
            handler.Attach(element);
        }
    }
}
