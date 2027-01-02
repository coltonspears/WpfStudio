using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Languages.Hover;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.GuestEditors;

/// <summary>
/// Shows what extensions say about the text under the mouse, in an editor that one of them has made.
/// </summary>
internal sealed class GuestTips : IDisposable
{
    private readonly EditorView _view;
    private readonly GuestHovers _hovers;
    private readonly IToolTipService _tips;
    private readonly ITroubles _troubles;
    private CancellationTokenSource _search = new();

    /// <summary>
    /// Begins to watch the mouse.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="hovers">What extensions say.</param>
    /// <param name="tips">Shows it.</param>
    /// <param name="troubles">Takes what goes wrong in extensions.</param>
    public GuestTips(EditorView view, GuestHovers hovers, IToolTipService tips, ITroubles troubles)
    {
        _view = view;
        _hovers = hovers;
        _tips = tips;
        _troubles = troubles;
        view.MouseHover += OnMouseHover;
    }

    /// <summary>
    /// Shows what extensions say about a place.
    /// </summary>
    /// <param name="offset">The place.</param>
    public async Task ShowAsync(int offset)
    {
        await _search.CancelAsync();
        _search.Dispose();
        _search = new CancellationTokenSource();
        var token = _search.Token;
        try
        {
            var contents = await _hovers.DescribeAsync(_view, offset, token);
            if (contents.Count == 0 || token.IsCancellationRequested || _view.IsClosed || offset >= _view.TextSnapshot.Length)
            {
                return;
            }

            var place = _view.TextSnapshot.CreateTrackingSpan(offset, 1, SpanTrackingMode.EdgeInclusive);
            _tips.CreatePresenter(_view, new ToolTipParameters(trackMouse: true)).StartOrUpdate(place, contents);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _troubles.Tell(_view.TextBuffer.ContentType.DisplayName, error);
        }
        catch (OperationCanceledException)
        {
            // The mouse is somewhere else now.
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.MouseHover -= OnMouseHover;
        _search.Cancel();
        _search.Dispose();
    }

    private void OnMouseHover(object? sender, MouseHoverEventArgs e) => _ = ShowAsync(e.Position);
}
