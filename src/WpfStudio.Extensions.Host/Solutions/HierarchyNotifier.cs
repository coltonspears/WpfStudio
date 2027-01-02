using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Tells the listeners of a project which of its files came and went.
/// </summary>
internal sealed class HierarchyNotifier
{
    private readonly Registrations<IVsHierarchyEvents> _listeners = new();

    /// <summary>
    /// Adds a listener.
    /// </summary>
    /// <param name="listener">The listener.</param>
    /// <param name="cookie">The number to remove it by.</param>
    /// <returns>A result of COM.</returns>
    public int Add(IVsHierarchyEvents listener, out uint cookie) => _listeners.Add(listener, out cookie);

    /// <summary>
    /// Removes a listener.
    /// </summary>
    /// <param name="cookie">Its number.</param>
    /// <returns>A result of COM.</returns>
    public int Remove(uint cookie) => _listeners.Remove(cookie);

    /// <summary>
    /// Passes on what came and went.
    /// </summary>
    /// <param name="change">The change.</param>
    public void Tell(ProjectFilesChangedMessage change)
    {
        foreach (var listener in _listeners.Items)
        {
            foreach (var gone in change.Removed)
            {
                listener.OnItemDeleted(gone.Id);
            }

            foreach (var added in change.Added)
            {
                listener.OnItemAdded(added.Parent?.Id ?? VSConstants.VSITEMID_ROOT, PreviousOf(added), added.Id);
            }
        }
    }

    private static uint PreviousOf(ProjectNode node)
    {
        var siblings = node.Parent?.Children ?? [];

        return siblings.ElementAtOrDefault(siblings.IndexOf(node) - 1)?.Id ?? VSConstants.VSITEMID_NIL;
    }
}
