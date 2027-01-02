using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Signatures;

/// <summary>
/// Shows the parameters of calls for extensions, which decide themselves when that is.
/// </summary>
[Export(typeof(ISignatureHelpBroker))]
internal sealed class SignatureBroker : ISignatureHelpBroker
{
    /// <summary>
    /// What a session takes.
    /// </summary>
    [Import]
    public required SessionServices Services { get; init; }

    /// <inheritdoc/>
    public ISignatureHelpSession? TriggerSignatureHelp(ITextView textView) =>
        TriggerSignatureHelp(textView, textView.TextSnapshot.CreateTrackingPoint(textView.Caret.Position.BufferPosition, PointTrackingMode.Positive), trackCaret: true);

    /// <inheritdoc/>
    public ISignatureHelpSession? TriggerSignatureHelp(ITextView textView, ITrackingPoint triggerPoint, bool trackCaret)
    {
        var session = CreateSignatureHelpSession(textView, triggerPoint, trackCaret);
        session?.Start();

        return session is { IsDismissed: false } ? session : null;
    }

    /// <inheritdoc/>
    public ISignatureHelpSession? CreateSignatureHelpSession(ITextView textView, ITrackingPoint triggerPoint, bool trackCaret) =>
        textView is EditorView view ? new SignatureSession(view, triggerPoint, Services) : null;

    /// <inheritdoc/>
    public void DismissAllSessions(ITextView textView)
    {
        foreach (var session in GetSessions(textView))
        {
            session.Dismiss();
        }
    }

    /// <inheritdoc/>
    public bool IsSignatureHelpActive(ITextView textView) => GetSessions(textView).Count > 0;

    /// <inheritdoc/>
    public ReadOnlyCollection<ISignatureHelpSession> GetSessions(ITextView textView) =>
        new([.. Services.Stacks.GetStackForTextView(textView).Sessions.OfType<ISignatureHelpSession>()]);
}
