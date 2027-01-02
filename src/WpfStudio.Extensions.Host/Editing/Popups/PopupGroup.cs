using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Popups;

/// <summary>
/// The small windows of one kind, such as those of completion.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="stack">All kinds.</param>
/// <param name="name">The name of this one.</param>
/// <param name="rank">How early it gets a place.</param>
internal sealed class PopupGroup(EditorView view, PopupStack stack, string name, int rank) : ISpaceReservationManager
{
    private const PopupStyles Leaving = PopupStyles.DismissOnMouseLeaveText | PopupStyles.DismissOnMouseLeaveTextOrContent;
    private readonly List<ISpaceReservationAgent> _agents = [];

    /// <inheritdoc/>
    public event EventHandler<SpaceReservationAgentChangedEventArgs>? AgentChanged;

    /// <inheritdoc/>
    public event EventHandler? LostAggregateFocus;

    /// <inheritdoc/>
    public event EventHandler? GotAggregateFocus;

    /// <inheritdoc/>
    public string Name { get; } = name;

    /// <inheritdoc/>
    public int Rank { get; } = rank;

    /// <inheritdoc/>
    public ReadOnlyCollection<ISpaceReservationAgent> Agents => new([.. _agents]);

    /// <inheritdoc/>
    public bool IsMouseOver => _agents.Any(agent => agent.IsMouseOver);

    /// <inheritdoc/>
    public bool HasAggregateFocus => _agents.Any(agent => agent.HasFocus);

    /// <inheritdoc/>
    public ISpaceReservationAgent CreatePopupAgent(ITrackingSpan visualSpan, PopupStyles style, UIElement content) => new PopupAgent(view, visualSpan, style, content);

    /// <inheritdoc/>
    public void UpdatePopupAgent(ISpaceReservationAgent agent, ITrackingSpan visualSpan, PopupStyles styles)
    {
        if (agent is PopupAgent popup)
        {
            popup.Span = visualSpan;
            popup.Style = styles;
            stack.Refresh();
        }
    }

    /// <inheritdoc/>
    public void AddAgent(ISpaceReservationAgent agent)
    {
        _agents.Add(agent);
        agent.GotFocus += OnGotFocus;
        agent.LostFocus += OnLostFocus;
        AgentChanged?.Invoke(this, new SpaceReservationAgentChangedEventArgs(null, agent));
        stack.Refresh();
    }

    /// <inheritdoc/>
    public bool RemoveAgent(ISpaceReservationAgent agent)
    {
        if (!_agents.Remove(agent))
        {
            return false;
        }

        agent.GotFocus -= OnGotFocus;
        agent.LostFocus -= OnLostFocus;
        agent.Hide();
        AgentChanged?.Invoke(this, new SpaceReservationAgentChangedEventArgs(agent, null));
        stack.Refresh();

        return true;
    }

    /// <inheritdoc/>
    public void PositionAndDisplay(GeometryGroup reservedGeometry)
    {
        foreach (var agent in _agents.ToList())
        {
            if (agent.PositionAndDisplay(reservedGeometry) is { } place)
            {
                reservedGeometry.Children.Add(place);
            }
            else
            {
                RemoveAgent(agent);
            }
        }
    }

    /// <summary>
    /// Closes the windows that stay only as long as the mouse is over their text.
    /// </summary>
    /// <param name="e">Where the mouse is.</param>
    public void FollowMouse(MouseEventArgs e)
    {
        List<PopupAgent> leaving = [.. _agents.OfType<PopupAgent>().Where(agent => (agent.Style & Leaving) != 0)];
        foreach (var agent in leaving)
        {
            var isOverText = agent.PlaceOfText() is { } place && Rect.Inflate(place, 2, 2).Contains(e.GetPosition(view.Area.TextView));
            var isOverContent = agent.Style.HasFlag(PopupStyles.DismissOnMouseLeaveTextOrContent) && agent.IsMouseOver;
            if (!isOverText && !isOverContent)
            {
                RemoveAgent(agent);
            }
        }
    }

    private void OnGotFocus(object? sender, EventArgs e) => GotAggregateFocus?.Invoke(this, EventArgs.Empty);

    private void OnLostFocus(object? sender, EventArgs e) => LostAggregateFocus?.Invoke(this, EventArgs.Empty);
}
