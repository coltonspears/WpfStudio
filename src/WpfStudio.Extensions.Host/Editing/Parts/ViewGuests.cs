using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Commanding;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Editor.DragDrop;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Parts;

/// <summary>
/// The parts of extensions that want to have something to do with editors.
/// </summary>
[Export]
internal sealed class ViewGuests
{
    /// <summary>
    /// Hear of new editors.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IWpfTextViewCreationListener, PartInfo>> Listeners { get; init; }

    /// <summary>
    /// Hear of new editors, and need nothing of WPF.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<ITextViewCreationListener, PartInfo>> PlainListeners { get; init; }

    /// <summary>
    /// Hear of new editors in the older form.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IVsTextViewCreationListener, PartInfo>> OlderListeners { get; init; }

    /// <summary>
    /// Hear when a text is shown or no longer shown.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IWpfTextViewConnectionListener, PartInfo>> Connections { get; init; }

    /// <summary>
    /// Hear when a text is shown or no longer shown, and need nothing of WPF.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<ITextViewConnectionListener, PartInfo>> PlainConnections { get; init; }

    /// <summary>
    /// Put something at the edges.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IWpfTextViewMarginProvider, PartInfo>> Margins { get; init; }

    /// <summary>
    /// Draw signs next to lines.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IGlyphFactoryProvider, PartInfo>> Glyphs { get; init; }

    /// <summary>
    /// Handle the mouse over the signs next to lines.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IGlyphMouseProcessorProvider, PartInfo>> GlyphMice { get; init; }

    /// <summary>
    /// Handle the mouse.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IMouseProcessorProvider, PartInfo>> Mice { get; init; }

    /// <summary>
    /// Handle keys.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IKeyProcessorProvider, PartInfo>> Keys { get; init; }

    /// <summary>
    /// Handle what is dropped.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IDropHandlerProvider, PartInfo>> Drops { get; init; }

    /// <summary>
    /// Handle commands.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<ICommandHandler, PartInfo>> Commands { get; init; }

    /// <summary>
    /// Keeps failures of extensions with them.
    /// </summary>
    [Import]
    public required IGuardedOperations Guard { get; init; }

    /// <summary>
    /// Whether an extension handles commands of an editor. Microsoft's own handlers don't count, as they only serve those of extensions.
    /// </summary>
    /// <param name="view">The editor.</param>
    public bool HasCommandHandlers(EditorView view) =>
        Make(Commands, view, handler => handler.GetType().Assembly == typeof(ITextView).Assembly ? null : handler).Count > 0;

    /// <summary>
    /// Makes what some parts have for an editor, in order.
    /// </summary>
    /// <typeparam name="TPart">The kind of part.</typeparam>
    /// <typeparam name="TResult">What it makes.</typeparam>
    /// <param name="parts">The parts.</param>
    /// <param name="view">The editor.</param>
    /// <param name="make">Makes it.</param>
    public IReadOnlyList<TResult> Make<TPart, TResult>(IEnumerable<Lazy<TPart, PartInfo>> parts, EditorView view, Func<TPart, TResult?> make)
        where TPart : class
        where TResult : class
    {
        List<TResult> results = [];
        foreach (var part in Orderer.Order(parts).Where(part => part.Metadata.Fits(view)))
        {
            if (Guard.InstantiateExtension(this, part, provider => provider is null ? null : make(provider)) is { } result)
            {
                results.Add(result);
            }
        }

        return results;
    }

    /// <summary>
    /// Calls the parts that are for an editor, in order.
    /// </summary>
    /// <typeparam name="TPart">The kind of part.</typeparam>
    /// <param name="parts">The parts.</param>
    /// <param name="view">The editor.</param>
    /// <param name="call">What to call.</param>
    public void Call<TPart>(IEnumerable<Lazy<TPart, PartInfo>> parts, EditorView view, Action<TPart> call)
        where TPart : class
    {
        foreach (var part in Make(parts, view, part => part))
        {
            Guard.CallExtensionPoint(part, () => call(part));
        }
    }
}
