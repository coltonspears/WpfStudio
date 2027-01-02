using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lists;

/// <summary>
/// Opens lists of the older kind: an extension decides itself when one opens, and which key takes an entry.
/// </summary>
[Export(typeof(ICompletionBroker))]
internal sealed class ListBroker : ICompletionBroker
{
    /// <summary>
    /// What a session takes.
    /// </summary>
    [Import]
    public required SessionServices Services { get; init; }

    /// <inheritdoc/>
    public ICompletionSession? TriggerCompletion(ITextView textView) =>
        TriggerCompletion(textView, textView.TextSnapshot.CreateTrackingPoint(textView.Caret.Position.BufferPosition, PointTrackingMode.Positive), trackCaret: true);

    /// <inheritdoc/>
    public ICompletionSession? TriggerCompletion(ITextView textView, ITrackingPoint triggerPoint, bool trackCaret)
    {
        var session = CreateCompletionSession(textView, triggerPoint, trackCaret);
        session?.Start();

        return session is { IsDismissed: false } ? session : null;
    }

    /// <inheritdoc/>
    public ICompletionSession? CreateCompletionSession(ITextView textView, ITrackingPoint triggerPoint, bool trackCaret) =>
        textView is EditorView view ? new ListSession(view, triggerPoint, Services) : null;

    /// <inheritdoc/>
    public void DismissAllSessions(ITextView textView)
    {
        foreach (var session in GetSessions(textView))
        {
            session.Dismiss();
        }
    }

    /// <inheritdoc/>
    public bool IsCompletionActive(ITextView textView) => GetSessions(textView).Count > 0;

    /// <inheritdoc/>
    public ReadOnlyCollection<ICompletionSession> GetSessions(ITextView textView) =>
        new([.. Services.Stacks.GetStackForTextView(textView).Sessions.OfType<ICompletionSession>()]);
}
