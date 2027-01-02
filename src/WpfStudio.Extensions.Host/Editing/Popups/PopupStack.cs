using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Popups;

/// <summary>
/// The small windows over an editor, which keep out of each other's way.
/// </summary>
internal sealed class PopupStack : IDisposable
{
    private readonly EditorView _view;
    private readonly List<string> _order;
    private readonly SortedList<int, PopupGroup> _groups = [];
    private bool _isQueued;

    /// <summary>
    /// Puts the kinds of windows in order.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="definitions">All kinds that there are.</param>
    public PopupStack(EditorView view, IEnumerable<Lazy<SpaceReservationManagerDefinition, IOrderable>> definitions)
    {
        _view = view;
        _order = [.. Orderer.Order(definitions).Select(definition => definition.Metadata.Name)];
        view.Area.TextView.MouseMove += OnMouseMove;
        view.Area.TextView.MouseLeave += OnMouseMove;
    }

    /// <summary>
    /// The mouse is over one of the windows.
    /// </summary>
    public bool IsMouseOver => _groups.Values.Any(group => group.IsMouseOver);

    /// <summary>
    /// One of the windows has the keyboard.
    /// </summary>
    public bool HasFocus => _groups.Values.Any(group => group.HasAggregateFocus);

    /// <summary>
    /// Finds the windows of a kind.
    /// </summary>
    /// <param name="name">The name of the kind.</param>
    public PopupGroup Get(string name)
    {
        var rank = _order.IndexOf(name);
        if (rank < 0)
        {
            _order.Add(name);
            rank = _order.Count - 1;
        }

        if (!_groups.TryGetValue(rank, out var group))
        {
            group = new PopupGroup(_view, this, name, rank);
            _groups.Add(rank, group);
        }

        return group;
    }

    /// <summary>
    /// Gives every window a place again, once what is going on now is over.
    /// </summary>
    public void Refresh()
    {
        if (_isQueued || _groups.Values.All(group => group.Agents.Count == 0))
        {
            return;
        }

        _isQueued = true;
        _ = _view.Area.Dispatcher.InvokeAsync(Place, DispatcherPriority.Loaded);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.Area.TextView.MouseMove -= OnMouseMove;
        _view.Area.TextView.MouseLeave -= OnMouseMove;
        foreach (var group in _groups.Values)
        {
            foreach (var agent in group.Agents)
            {
                group.RemoveAgent(agent);
            }
        }
    }

    private void Place()
    {
        _isQueued = false;
        if (_view.IsClosed)
        {
            return;
        }

        var reserved = new GeometryGroup();
        foreach (var group in _groups.Values.ToList())
        {
            group.PositionAndDisplay(reserved);
        }
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        foreach (var group in _groups.Values.ToList())
        {
            group.FollowMouse(e);
        }
    }
}
