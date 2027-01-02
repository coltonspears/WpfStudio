using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;

#pragma warning disable CS0618 // The older kind of hover information is what this is about.

namespace WpfStudio.Extensions.Host.Editing.Languages.Hover;

/// <summary>
/// Makes newer sources of older ones.
/// </summary>
/// <param name="provider">Makes the older ones.</param>
/// <param name="services">What a session takes.</param>
internal sealed class OlderHoverProvider(IQuickInfoSourceProvider provider, SessionServices services) : IAsyncQuickInfoSourceProvider
{
    /// <inheritdoc/>
    public IAsyncQuickInfoSource? TryCreateQuickInfoSource(ITextBuffer textBuffer) =>
        provider.TryCreateQuickInfoSource(textBuffer) is { } source ? new OlderHoverSource(source, services) : null;
}
