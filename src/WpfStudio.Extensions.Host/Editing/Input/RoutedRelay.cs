using System.Windows;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Input;

/// <summary>
/// Passes the events of an element on to parts of extensions.
/// </summary>
/// <typeparam name="TProcessor">The kind of part.</typeparam>
/// <param name="element">The element.</param>
/// <param name="processors">The parts.</param>
/// <param name="guard">Keeps failures of extensions with them.</param>
/// <param name="seesHandled">Whether a part also wants events that somebody has handled already.</param>
internal sealed class RoutedRelay<TProcessor>(UIElement element, IReadOnlyList<TProcessor> processors, IGuardedOperations guard, Func<TProcessor, bool> seesHandled) : IDisposable
    where TProcessor : class
{
    private readonly List<Action> _undo = [];

    /// <summary>
    /// Passes an event on until somebody has handled it.
    /// </summary>
    /// <typeparam name="T">What the event tells.</typeparam>
    /// <param name="routed">The event.</param>
    /// <param name="call">What to call.</param>
    public void Before<T>(RoutedEvent routed, Action<TProcessor, T> call)
        where T : RoutedEventArgs => Listen<T>(routed, (processor, e) =>
        {
            if (!e.Handled || seesHandled(processor))
            {
                call(processor, e);
            }
        });

    /// <summary>
    /// Passes an event on to all, handled or not.
    /// </summary>
    /// <typeparam name="T">What the event tells.</typeparam>
    /// <param name="routed">The event.</param>
    /// <param name="call">What to call.</param>
    public void After<T>(RoutedEvent routed, Action<TProcessor, T> call)
        where T : RoutedEventArgs => Listen(routed, call);

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var undo in _undo)
        {
            undo();
        }

        _undo.Clear();
    }

    private void Listen<T>(RoutedEvent routed, Action<TProcessor, T> call)
        where T : RoutedEventArgs
    {
        if (processors.Count == 0)
        {
            return;
        }

        var receiver = new Receiver<T>(e =>
        {
            foreach (var processor in processors)
            {
                guard.CallExtensionPoint(processor, () => call(processor, e));
            }
        });
        var handler = Delegate.CreateDelegate(routed.HandlerType, receiver, nameof(Receiver<>.Receive));
        element.AddHandler(routed, handler, handledEventsToo: true);
        _undo.Add(() => element.RemoveHandler(routed, handler));
    }

    // Each event has a type of handler of its own, which a lambda can't be turned into without naming it.
    private sealed class Receiver<T>(Action<T> action)
        where T : RoutedEventArgs
    {
        public void Receive(object sender, T e) => action(e);
    }
}
