using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Languages.Popups;

/// <summary>
/// What extensions have open over each editor.
/// </summary>
[Export(typeof(IIntellisenseSessionStackMapService))]
internal sealed class SessionStacks : IIntellisenseSessionStackMapService
{
    /// <inheritdoc/>
    public IIntellisenseSessionStack GetStackForTextView(ITextView textView) => textView.Properties.GetOrCreateSingletonProperty(() => new SessionStack());

    /// <summary>
    /// Takes a session off, wherever it stands.
    /// </summary>
    /// <param name="stack">What is open.</param>
    /// <param name="session">The session.</param>
    public static void Remove(IIntellisenseSessionStack stack, IIntellisenseSession session) => (stack as SessionStack)?.Remove(session);
}
