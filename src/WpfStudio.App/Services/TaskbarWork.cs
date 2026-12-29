using System.Windows;
using System.Windows.Shell;

namespace WpfStudio.App.Services;

/// <summary>What the window's button in the taskbar says about the work going on.</summary>
public enum TaskbarState
{
    None,
    /// <summary>Something runs that the user may be waiting for in another window.</summary>
    Working,
    /// <summary>The last build failed.</summary>
    Failed,
}

/// <summary>Shows a <see cref="TaskbarState"/> on a window's taskbar button. A failure is shown until the user comes to the window, and not at all to someone already in it.</summary>
public static class TaskbarWork
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(TaskbarState), typeof(TaskbarWork), new PropertyMetadata(TaskbarState.None, StateChanged));
    public static TaskbarState GetState(DependencyObject target) => (TaskbarState)target.GetValue(StateProperty);
    public static void SetState(DependencyObject target, TaskbarState value) => target.SetValue(StateProperty, value);

    private static void StateChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Window window) return;
        window.Activated -= Activated;
        window.TaskbarItemInfo ??= new TaskbarItemInfo();
        Show(window, args.NewValue switch
        {
            TaskbarState.Working => TaskbarItemProgressState.Indeterminate,
            TaskbarState.Failed when !window.IsActive => TaskbarItemProgressState.Error,
            _ => TaskbarItemProgressState.None,
        });
        if (window.TaskbarItemInfo.ProgressState == TaskbarItemProgressState.Error) window.Activated += Activated;
    }

    private static void Activated(object? sender, EventArgs args)
    {
        var window = (Window)sender!;
        window.Activated -= Activated;
        Show(window, TaskbarItemProgressState.None);
    }

    private static void Show(Window window, TaskbarItemProgressState state)
    {
        // The red of a failure fills as much of the button as this says.
        window.TaskbarItemInfo.ProgressValue = 1;
        window.TaskbarItemInfo.ProgressState = state;
    }
}
