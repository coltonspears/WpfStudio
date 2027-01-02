using System.Windows;
using System.Windows.Input;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Input;

/// <summary>
/// Shows extensions the keys that are pressed in an editor.
/// </summary>
internal static class KeyEvents
{
    /// <summary>
    /// Begins to pass events on.
    /// </summary>
    /// <param name="element">The editor.</param>
    /// <param name="processors">The extensions' parts.</param>
    /// <param name="guard">Keeps failures of extensions with them.</param>
    /// <returns>Ends it.</returns>
    public static IDisposable Relay(UIElement element, IReadOnlyList<KeyProcessor> processors, IGuardedOperations guard)
    {
        var relay = new RoutedRelay<KeyProcessor>(element, processors, guard, processor => processor.IsInterestedInHandledEvents);
        relay.Before<KeyEventArgs>(UIElement.PreviewKeyDownEvent, (processor, e) => processor.PreviewKeyDown(e));
        relay.Before<KeyEventArgs>(UIElement.KeyDownEvent, (processor, e) => processor.KeyDown(e));
        relay.Before<KeyEventArgs>(UIElement.PreviewKeyUpEvent, (processor, e) => processor.PreviewKeyUp(e));
        relay.Before<KeyEventArgs>(UIElement.KeyUpEvent, (processor, e) => processor.KeyUp(e));
        relay.Before<TextCompositionEventArgs>(TextCompositionManager.PreviewTextInputStartEvent, (processor, e) => processor.PreviewTextInputStart(e));
        relay.Before<TextCompositionEventArgs>(TextCompositionManager.TextInputStartEvent, (processor, e) => processor.TextInputStart(e));
        relay.Before<TextCompositionEventArgs>(TextCompositionManager.PreviewTextInputUpdateEvent, (processor, e) => processor.PreviewTextInputUpdate(e));
        relay.Before<TextCompositionEventArgs>(TextCompositionManager.TextInputUpdateEvent, (processor, e) => processor.TextInputUpdate(e));
        relay.Before<TextCompositionEventArgs>(UIElement.PreviewTextInputEvent, (processor, e) => processor.PreviewTextInput(e));
        relay.Before<TextCompositionEventArgs>(UIElement.TextInputEvent, (processor, e) => processor.TextInput(e));

        return relay;
    }
}
