using System.Windows;
using System.Windows.Input;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Handles nothing, so that a part only needs to write what it cares about.
/// </summary>
public abstract class MouseProcessorBase : IMouseProcessor
{
    /// <inheritdoc/>
    public virtual void PreprocessMouseLeftButtonDown(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseLeftButtonDown(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessMouseRightButtonDown(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseRightButtonDown(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessMouseLeftButtonUp(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseLeftButtonUp(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessMouseRightButtonUp(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseRightButtonUp(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessMouseUp(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseUp(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessMouseDown(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseDown(MouseButtonEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessMouseMove(MouseEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseMove(MouseEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessMouseWheel(MouseWheelEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseWheel(MouseWheelEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessMouseEnter(MouseEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseEnter(MouseEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessMouseLeave(MouseEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessMouseLeave(MouseEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessDragLeave(DragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessDragLeave(DragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessDragOver(DragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessDragOver(DragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessDragEnter(DragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessDragEnter(DragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessDrop(DragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessDrop(DragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessQueryContinueDrag(QueryContinueDragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessQueryContinueDrag(QueryContinueDragEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PreprocessGiveFeedback(GiveFeedbackEventArgs e)
    {
    }

    /// <inheritdoc/>
    public virtual void PostprocessGiveFeedback(GiveFeedbackEventArgs e)
    {
    }
}
