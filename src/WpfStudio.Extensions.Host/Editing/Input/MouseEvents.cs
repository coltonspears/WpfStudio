using System.Windows;
using System.Windows.Input;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Input;

/// <summary>
/// Shows extensions what the mouse does over an element, before and after the element reacts to it.
/// </summary>
internal static class MouseEvents
{
    /// <summary>
    /// Begins to pass events on.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="processors">The extensions' parts.</param>
    /// <param name="guard">Keeps failures of extensions with them.</param>
    /// <returns>Ends it.</returns>
    public static IDisposable Relay(UIElement element, IReadOnlyList<IMouseProcessor> processors, IGuardedOperations guard)
    {
        var relay = new RoutedRelay<IMouseProcessor>(element, processors, guard, _ => false);
        AddButtons(relay);
        AddMoves(relay);
        AddDrags(relay);

        return relay;
    }

    private static void AddButtons(RoutedRelay<IMouseProcessor> relay)
    {
        relay.Before<MouseButtonEventArgs>(UIElement.PreviewMouseDownEvent, (processor, e) => processor.PreprocessMouseDown(e));
        relay.Before<MouseButtonEventArgs>(UIElement.PreviewMouseLeftButtonDownEvent, (processor, e) => processor.PreprocessMouseLeftButtonDown(e));
        relay.Before<MouseButtonEventArgs>(UIElement.PreviewMouseRightButtonDownEvent, (processor, e) => processor.PreprocessMouseRightButtonDown(e));
        relay.Before<MouseButtonEventArgs>(UIElement.PreviewMouseUpEvent, (processor, e) => processor.PreprocessMouseUp(e));
        relay.Before<MouseButtonEventArgs>(UIElement.PreviewMouseLeftButtonUpEvent, (processor, e) => processor.PreprocessMouseLeftButtonUp(e));
        relay.Before<MouseButtonEventArgs>(UIElement.PreviewMouseRightButtonUpEvent, (processor, e) => processor.PreprocessMouseRightButtonUp(e));
        relay.After<MouseButtonEventArgs>(UIElement.MouseDownEvent, (processor, e) => processor.PostprocessMouseDown(e));
        relay.After<MouseButtonEventArgs>(UIElement.MouseLeftButtonDownEvent, (processor, e) => processor.PostprocessMouseLeftButtonDown(e));
        relay.After<MouseButtonEventArgs>(UIElement.MouseRightButtonDownEvent, (processor, e) => processor.PostprocessMouseRightButtonDown(e));
        relay.After<MouseButtonEventArgs>(UIElement.MouseUpEvent, (processor, e) => processor.PostprocessMouseUp(e));
        relay.After<MouseButtonEventArgs>(UIElement.MouseLeftButtonUpEvent, (processor, e) => processor.PostprocessMouseLeftButtonUp(e));
        relay.After<MouseButtonEventArgs>(UIElement.MouseRightButtonUpEvent, (processor, e) => processor.PostprocessMouseRightButtonUp(e));
    }

    private static void AddMoves(RoutedRelay<IMouseProcessor> relay)
    {
        relay.Before<MouseEventArgs>(UIElement.PreviewMouseMoveEvent, (processor, e) => processor.PreprocessMouseMove(e));
        relay.After<MouseEventArgs>(UIElement.MouseMoveEvent, (processor, e) => processor.PostprocessMouseMove(e));
        relay.Before<MouseWheelEventArgs>(UIElement.PreviewMouseWheelEvent, (processor, e) => processor.PreprocessMouseWheel(e));
        relay.After<MouseWheelEventArgs>(UIElement.MouseWheelEvent, (processor, e) => processor.PostprocessMouseWheel(e));
        relay.After<MouseEventArgs>(UIElement.MouseEnterEvent, (processor, e) =>
        {
            processor.PreprocessMouseEnter(e);
            processor.PostprocessMouseEnter(e);
        });
        relay.After<MouseEventArgs>(UIElement.MouseLeaveEvent, (processor, e) =>
        {
            processor.PreprocessMouseLeave(e);
            processor.PostprocessMouseLeave(e);
        });
    }

    private static void AddDrags(RoutedRelay<IMouseProcessor> relay)
    {
        relay.Before<DragEventArgs>(UIElement.PreviewDragEnterEvent, (processor, e) => processor.PreprocessDragEnter(e));
        relay.Before<DragEventArgs>(UIElement.PreviewDragOverEvent, (processor, e) => processor.PreprocessDragOver(e));
        relay.Before<DragEventArgs>(UIElement.PreviewDragLeaveEvent, (processor, e) => processor.PreprocessDragLeave(e));
        relay.Before<DragEventArgs>(UIElement.PreviewDropEvent, (processor, e) => processor.PreprocessDrop(e));
        relay.After<DragEventArgs>(UIElement.DragEnterEvent, (processor, e) => processor.PostprocessDragEnter(e));
        relay.After<DragEventArgs>(UIElement.DragOverEvent, (processor, e) => processor.PostprocessDragOver(e));
        relay.After<DragEventArgs>(UIElement.DragLeaveEvent, (processor, e) => processor.PostprocessDragLeave(e));
        relay.After<DragEventArgs>(UIElement.DropEvent, (processor, e) => processor.PostprocessDrop(e));
        relay.Before<QueryContinueDragEventArgs>(UIElement.PreviewQueryContinueDragEvent, (processor, e) => processor.PreprocessQueryContinueDrag(e));
        relay.After<QueryContinueDragEventArgs>(UIElement.QueryContinueDragEvent, (processor, e) => processor.PostprocessQueryContinueDrag(e));
        relay.Before<GiveFeedbackEventArgs>(UIElement.PreviewGiveFeedbackEvent, (processor, e) => processor.PreprocessGiveFeedback(e));
        relay.After<GiveFeedbackEventArgs>(UIElement.GiveFeedbackEvent, (processor, e) => processor.PostprocessGiveFeedback(e));
    }
}
