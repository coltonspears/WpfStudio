using System.Windows;

namespace Microsoft.VisualStudio.Extensibility.UI.Xaml;

/// <summary>
/// What happens at the events of an element.
/// </summary>
public class EventHandlerCollection : FreezableCollection<EventHandler>
{
    /// <inheritdoc/>
    protected override Freezable CreateInstanceCore() => new EventHandlerCollection();
}
