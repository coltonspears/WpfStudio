using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Popups;

/// <summary>
/// The window over the text that holds what a session shows.
/// </summary>
internal sealed class SessionPopup : IDisposable
{
    private readonly IPopupIntellisensePresenter _presenter;
    private readonly ISpaceReservationManager _group;
    private readonly Action _dismiss;
    private ISpaceReservationAgent? _agent;

    /// <summary>
    /// Opens it.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="presenter">What it holds.</param>
    /// <param name="dismiss">Ends the session, because the window has closed by itself.</param>
    public SessionPopup(EditorView view, IPopupIntellisensePresenter presenter, Action dismiss)
    {
        _presenter = presenter;
        _dismiss = dismiss;
        _group = view.GetSpaceReservationManager(presenter.SpaceReservationManagerName);
        _group.AgentChanged += OnAgentChanged;
        presenter.SurfaceElementChanged += OnChanged;
        presenter.PresentationSpanChanged += OnChanged;
        Show();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _group.AgentChanged -= OnAgentChanged;
        _presenter.SurfaceElementChanged -= OnChanged;
        _presenter.PresentationSpanChanged -= OnChanged;
        Hide();
    }

    private void Show()
    {
        if (_presenter is { SurfaceElement: { } content, PresentationSpan: { } span })
        {
            _agent = _group.CreatePopupAgent(span, _presenter.PopupStyles | PopupStyles.PositionClosest, content);
            _group.AddAgent(_agent);
        }
    }

    private void Hide()
    {
        if (_agent is { } agent)
        {
            _agent = null;
            _group.RemoveAgent(agent);
        }
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        Hide();
        Show();
    }

    private void OnAgentChanged(object? sender, SpaceReservationAgentChangedEventArgs e)
    {
        if (e.OldAgent is not null && ReferenceEquals(e.OldAgent, _agent))
        {
            _agent = null;
            _dismiss();
        }
    }
}
