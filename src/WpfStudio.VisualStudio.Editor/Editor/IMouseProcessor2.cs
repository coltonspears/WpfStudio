using System.Windows.Input;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Handles fingers and pens over an editor too.
/// </summary>
public interface IMouseProcessor2 : IMouseProcessor
{
    /// <summary>
    /// A finger touches, before the editor handles it.
    /// </summary>
    void PreprocessTouchDown(TouchEventArgs e);

    /// <summary>
    /// A finger touches, after the editor has handled it.
    /// </summary>
    void PostprocessTouchDown(TouchEventArgs e);

    /// <summary>
    /// A finger leaves, before the editor handles it.
    /// </summary>
    void PreprocessTouchUp(TouchEventArgs e);

    /// <summary>
    /// A finger leaves, after the editor has handled it.
    /// </summary>
    void PostprocessTouchUp(TouchEventArgs e);

    /// <summary>
    /// A gesture is made, before the editor handles it.
    /// </summary>
    void PreprocessStylusSystemGesture(StylusSystemGestureEventArgs e);

    /// <summary>
    /// A gesture is made, after the editor has handled it.
    /// </summary>
    void PostprocessStylusSystemGesture(StylusSystemGestureEventArgs e);

    /// <summary>
    /// The fingers let go, before the editor handles it.
    /// </summary>
    void PreprocessManipulationInertiaStarting(ManipulationInertiaStartingEventArgs e);

    /// <summary>
    /// The fingers let go, after the editor has handled it.
    /// </summary>
    void PostprocessManipulationInertiaStarting(ManipulationInertiaStartingEventArgs e);

    /// <summary>
    /// Fingers begin to move something, before the editor handles it.
    /// </summary>
    void PreprocessManipulationStarting(ManipulationStartingEventArgs e);

    /// <summary>
    /// Fingers begin to move something, after the editor has handled it.
    /// </summary>
    void PostprocessManipulationStarting(ManipulationStartingEventArgs e);

    /// <summary>
    /// Fingers move something, before the editor handles it.
    /// </summary>
    void PreprocessManipulationDelta(ManipulationDeltaEventArgs e);

    /// <summary>
    /// Fingers move something, after the editor has handled it.
    /// </summary>
    void PostprocessManipulationDelta(ManipulationDeltaEventArgs e);

    /// <summary>
    /// Fingers have moved something, before the editor handles it.
    /// </summary>
    void PreprocessManipulationCompleted(ManipulationCompletedEventArgs e);

    /// <summary>
    /// Fingers have moved something, after the editor has handled it.
    /// </summary>
    void PostprocessManipulationCompleted(ManipulationCompletedEventArgs e);
}
