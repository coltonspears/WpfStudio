using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text.Adornments;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Views;

#pragma warning disable CS0618 // The older kind of hover information is what this is about.

namespace WpfStudio.Extensions.Host.Editing.Languages.Hover;

/// <summary>
/// A source of the older kind in the newer form.
/// </summary>
/// <param name="source">The older one.</param>
/// <param name="services">What a session takes.</param>
internal sealed class OlderHoverSource(IQuickInfoSource source, SessionServices services) : IAsyncQuickInfoSource
{
    /// <inheritdoc/>
    public async Task<QuickInfoItem?> GetQuickInfoItemAsync(IAsyncQuickInfoSession session, CancellationToken cancellationToken = default)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        if (session.TextView is not EditorView view)
        {
            return null;
        }

        var older = new OlderHoverSession(view, session.GetTriggerPoint(view.TextBuffer), services);
        source.AugmentQuickInfoSession(older, older.QuickInfoContent, out var span);

        return older.QuickInfoContent.Count == 0 ? null : new QuickInfoItem(span, new ContainerElement(ContainerElementStyle.Stacked, older.QuickInfoContent));
    }

    /// <inheritdoc/>
    public void Dispose() => source.Dispose();
}
