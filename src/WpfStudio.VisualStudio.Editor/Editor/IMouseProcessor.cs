using System.Windows;
using System.Windows.Input;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Handles the mouse over an editor.
/// </summary>
public interface IMouseProcessor
{
    /// <summary>
    /// The left button is pressed, before the editor handles it.
    /// </summary>
    void PreprocessMouseLeftButtonDown(MouseButtonEventArgs e);

    /// <summary>
    /// The left button is pressed, after the editor has handled it.
    /// </summary>
    void PostprocessMouseLeftButtonDown(MouseButtonEventArgs e);

    /// <summary>
    /// The right button is pressed, before the editor handles it.
    /// </summary>
    void PreprocessMouseRightButtonDown(MouseButtonEventArgs e);

    /// <summary>
    /// The right button is pressed, after the editor has handled it.
    /// </summary>
    void PostprocessMouseRightButtonDown(MouseButtonEventArgs e);

    /// <summary>
    /// The left button is released, before the editor handles it.
    /// </summary>
    void PreprocessMouseLeftButtonUp(MouseButtonEventArgs e);

    /// <summary>
    /// The left button is released, after the editor has handled it.
    /// </summary>
    void PostprocessMouseLeftButtonUp(MouseButtonEventArgs e);

    /// <summary>
    /// The right button is released, before the editor handles it.
    /// </summary>
    void PreprocessMouseRightButtonUp(MouseButtonEventArgs e);

    /// <summary>
    /// The right button is released, after the editor has handled it.
    /// </summary>
    void PostprocessMouseRightButtonUp(MouseButtonEventArgs e);

    /// <summary>
    /// A button is released, before the editor handles it.
    /// </summary>
    void PreprocessMouseUp(MouseButtonEventArgs e);

    /// <summary>
    /// A button is released, after the editor has handled it.
    /// </summary>
    void PostprocessMouseUp(MouseButtonEventArgs e);

    /// <summary>
    /// A button is pressed, before the editor handles it.
    /// </summary>
    void PreprocessMouseDown(MouseButtonEventArgs e);

    /// <summary>
    /// A button is pressed, after the editor has handled it.
    /// </summary>
    void PostprocessMouseDown(MouseButtonEventArgs e);

    /// <summary>
    /// The mouse moves, before the editor handles it.
    /// </summary>
    void PreprocessMouseMove(MouseEventArgs e);

    /// <summary>
    /// The mouse moves, after the editor has handled it.
    /// </summary>
    void PostprocessMouseMove(MouseEventArgs e);

    /// <summary>
    /// The wheel turns, before the editor handles it.
    /// </summary>
    void PreprocessMouseWheel(MouseWheelEventArgs e);

    /// <summary>
    /// The wheel turns, after the editor has handled it.
    /// </summary>
    void PostprocessMouseWheel(MouseWheelEventArgs e);

    /// <summary>
    /// The mouse comes in, before the editor handles it.
    /// </summary>
    void PreprocessMouseEnter(MouseEventArgs e);

    /// <summary>
    /// The mouse comes in, after the editor has handled it.
    /// </summary>
    void PostprocessMouseEnter(MouseEventArgs e);

    /// <summary>
    /// The mouse goes out, before the editor handles it.
    /// </summary>
    void PreprocessMouseLeave(MouseEventArgs e);

    /// <summary>
    /// The mouse goes out, after the editor has handled it.
    /// </summary>
    void PostprocessMouseLeave(MouseEventArgs e);

    /// <summary>
    /// Something is dragged out, before the editor handles it.
    /// </summary>
    void PreprocessDragLeave(DragEventArgs e);

    /// <summary>
    /// Something is dragged out, after the editor has handled it.
    /// </summary>
    void PostprocessDragLeave(DragEventArgs e);

    /// <summary>
    /// Something is dragged over the editor, before the editor handles it.
    /// </summary>
    void PreprocessDragOver(DragEventArgs e);

    /// <summary>
    /// Something is dragged over the editor, after the editor has handled it.
    /// </summary>
    void PostprocessDragOver(DragEventArgs e);

    /// <summary>
    /// Something is dragged in, before the editor handles it.
    /// </summary>
    void PreprocessDragEnter(DragEventArgs e);

    /// <summary>
    /// Something is dragged in, after the editor has handled it.
    /// </summary>
    void PostprocessDragEnter(DragEventArgs e);

    /// <summary>
    /// Something is dropped, before the editor handles it.
    /// </summary>
    void PreprocessDrop(DragEventArgs e);

    /// <summary>
    /// Something is dropped, after the editor has handled it.
    /// </summary>
    void PostprocessDrop(DragEventArgs e);

    /// <summary>
    /// Asks whether dragging goes on, before the editor handles it.
    /// </summary>
    void PreprocessQueryContinueDrag(QueryContinueDragEventArgs e);

    /// <summary>
    /// Asks whether dragging goes on, after the editor has handled it.
    /// </summary>
    void PostprocessQueryContinueDrag(QueryContinueDragEventArgs e);

    /// <summary>
    /// Asks for the pointer while dragging, before the editor handles it.
    /// </summary>
    void PreprocessGiveFeedback(GiveFeedbackEventArgs e);

    /// <summary>
    /// Asks for the pointer while dragging, after the editor has handled it.
    /// </summary>
    void PostprocessGiveFeedback(GiveFeedbackEventArgs e);
}
