using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lists;

/// <summary>
/// What finds the entries of lists that extensions open themselves, once for each text.
/// </summary>
internal static class ListSources
{
    /// <summary>
    /// Those for the text of an editor.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="services">What it takes.</param>
    public static IReadOnlyList<ICompletionSource> Of(EditorView view, SessionServices services) =>
        view.TextBuffer.Properties.GetOrCreateSingletonProperty(typeof(ListSources), () => Make(view, services));

    private static IReadOnlyList<ICompletionSource> Make(EditorView view, SessionServices services) =>
    [
        .. Orderer.Order(services.Languages.OlderCompletions)
            .Where(provider => provider.Metadata.Fits(view))
            .Select(provider => services.Guard.InstantiateExtension(view, provider, maker => maker?.TryCreateCompletionSource(view.TextBuffer)))
            .OfType<ICompletionSource>()
    ];
}
