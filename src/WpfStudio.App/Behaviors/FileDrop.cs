using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfStudio.App.Behaviors;

/// <summary>
/// Files and folders dragged from Windows onto the window are handed to a command as their paths. Solution Explorer takes those
/// dropped on a project or folder itself, to copy them there. Text dragged within or between editors is left alone.
/// </summary>
public static class FileDrop
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(FileDrop), new PropertyMetadata(null, CommandChanged));
    public static void SetCommand(DependencyObject target, ICommand? value) => target.SetValue(CommandProperty, value);
    public static ICommand? GetCommand(DependencyObject target) => (ICommand?)target.GetValue(CommandProperty);

    /// <summary>The paths dragged, or none when something else is dragged.</summary>
    internal static IReadOnlyList<string> PathsIn(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] paths ? paths : [];

    private static void CommandChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        if (owner is not Window window) return;
        window.PreviewDragEnter -= Over;
        window.PreviewDragOver -= Over;
        window.PreviewDrop -= Drop;
        window.AllowDrop = args.NewValue is not null;
        if (args.NewValue is null) return;
        // Before the element under the pointer: a text box or the editor would refuse files as it refuses all but text.
        window.PreviewDragEnter += Over;
        window.PreviewDragOver += Over;
        window.PreviewDrop += Drop;
    }

    private static void Over(object sender, DragEventArgs args)
    {
        if (!args.Data.GetDataPresent(DataFormats.FileDrop) || TakesFiles(args.OriginalSource)) return;
        args.Effects = EffectOf(args);
        args.Handled = true;
    }

    private static DragDropEffects EffectOf(DragEventArgs args) => args.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : args.AllowedEffects & DragDropEffects.Link;

    private static void Drop(object sender, DragEventArgs args)
    {
        if (TakesFiles(args.OriginalSource) || PathsIn(args.Data) is not { Count: > 0 } paths) return;
        // Never a move, after which the files' own program may delete them.
        args.Effects = EffectOf(args);
        args.Handled = true;
        // Windows waits for the drop to end, so nothing that takes time may happen in it.
        var window = (Window)sender;
        _ = window.Dispatcher.BeginInvoke(() =>
        {
            window.Activate();
            if (GetCommand(window) is { } command && command.CanExecute(paths)) command.Execute(paths);
        });
    }

    private static bool TakesFiles(object source)
    {
        for (var element = source as DependencyObject; element is not null; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is TreeView tree) return ExplorerDragDrop.GetDropCommand(tree) is not null && ExplorerDragDrop.Target(source) is not null;
        }
        return false;
    }
}
