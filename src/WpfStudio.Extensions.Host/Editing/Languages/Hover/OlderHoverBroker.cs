using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Views;

#pragma warning disable CS0618 // The older kind of hover information is what this is about.

namespace WpfStudio.Extensions.Host.Editing.Languages.Hover;

/// <summary>
/// Opens hover information for older extensions. They do so when the pointer rests, which is when WpfStudio shows it anyway, with
/// what they say in it.
/// </summary>
[Export(typeof(IQuickInfoBroker))]
internal sealed class OlderHoverBroker : IQuickInfoBroker
{
    /// <summary>
    /// What a session takes.
    /// </summary>
    [Import]
    public required SessionServices Services { get; init; }

    /// <inheritdoc/>
    public bool IsQuickInfoActive(ITextView textView) => false;

    /// <inheritdoc/>
    public IQuickInfoSession? TriggerQuickInfo(ITextView textView) =>
        TriggerQuickInfo(textView, textView.TextSnapshot.CreateTrackingPoint(textView.Caret.Position.BufferPosition, PointTrackingMode.Negative), trackMouse: false);

    /// <inheritdoc/>
    public IQuickInfoSession? TriggerQuickInfo(ITextView textView, ITrackingPoint triggerPoint, bool trackMouse) =>
        CreateQuickInfoSession(textView, triggerPoint, trackMouse);

    /// <inheritdoc/>
    public IQuickInfoSession? CreateQuickInfoSession(ITextView textView, ITrackingPoint triggerPoint, bool trackMouse) =>
        textView is EditorView view ? new OlderHoverSession(view, triggerPoint, Services) : null;

    /// <inheritdoc/>
    public ReadOnlyCollection<IQuickInfoSession> GetSessions(ITextView textView) => new([]);
}
