using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// A message bar of an extension.
/// </summary>
/// <param name="infoBars">WpfStudio's message bars.</param>
/// <param name="infoBar">What the bar says.</param>
internal sealed class InfoBarElement(IIdeInfoBars infoBars, IVsInfoBar infoBar) : IVsInfoBarUIElement
{
    private readonly Registrations<IVsInfoBarUIEvents> _listeners = new();
    private IDisposable? _shown;

    /// <summary>
    /// Shows the bar.
    /// </summary>
    public void Show() => _shown ??= infoBars.Show(new InfoBarContribution(TextOf(infoBar), KindOf(infoBar), "")
    {
        Actions = [.. ActionsOf(infoBar.ActionItems)],
        Closed = NotifyClosed
    });

    /// <inheritdoc/>
    public int Advise(IVsInfoBarUIEvents eventSink, out uint cookie) => _listeners.Add(eventSink, out cookie);

    /// <inheritdoc/>
    public int Unadvise(uint cookie) => _listeners.Remove(cookie);

    /// <inheritdoc/>
    public int Close()
    {
        if (_shown is not null)
        {
            _shown.Dispose();
            NotifyClosed();
        }

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int get_DataSource(out IVsUISimpleDataSource? ppDataSource)
    {
        ppDataSource = null;

        return VSConstants.E_NOTIMPL;
    }

    /// <inheritdoc/>
    public int put_DataSource(IVsUISimpleDataSource pDataSource) => VSConstants.E_NOTIMPL;

    /// <inheritdoc/>
    public int TranslateAccelerator(IVsUIAccelerator pAccel) => VSConstants.S_FALSE;

    /// <inheritdoc/>
    public int GetUIObject(out object? ppUnk)
    {
        // WpfStudio draws the bar itself, so there is no control to hand out.
        ppUnk = null;

        return VSConstants.E_NOTIMPL;
    }

    private static string TextOf(IVsInfoBar infoBar) => infoBar.TextSpans is { } spans
        ? string.Concat(Enumerable.Range(0, spans.Count).Select(index => spans.GetSpan(index).Text))
        : "";

    private IEnumerable<InfoBarAction> ActionsOf(IVsInfoBarActionItemCollection? items) => items is null
        ? []
        : Enumerable.Range(0, items.Count).Select(index => ActionOf(items.GetItem(index)));

    private static InfoBarKind KindOf(IVsInfoBar infoBar) => OwnImages.GlyphOf(infoBar.Image) switch
    {
        "Error"       => InfoBarKind.Error,
        "Warning"     => InfoBarKind.Warning,
        _             => InfoBarKind.Information
    };

    private InfoBarAction ActionOf(IVsInfoBarActionItem item) => new(item.Text, () =>
    {
        foreach (var listener in _listeners.Items)
        {
            listener.OnActionItemClicked(this, item);
        }

        return Task.CompletedTask;
    });

    private void NotifyClosed()
    {
        _shown = null;
        foreach (var listener in _listeners.Items)
        {
            listener.OnClosed(this);
        }
    }
}
