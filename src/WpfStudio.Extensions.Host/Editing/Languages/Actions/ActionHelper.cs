using Microsoft.VisualStudio.Text;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensions.Host.Editing.Sessions;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Actions;

/// <summary>
/// Gives the corrections of extensions to WpfStudio's light bulb.
/// </summary>
/// <param name="sessions">The editors that extensions have something to do with.</param>
internal sealed class ActionHelper(IOpenSessions sessions) : IActionHelper
{
    /// <inheritdoc/>
    public Task<CodeActionKind?> ProbeAsync(CodePlace place, CancellationToken cancellationToken = default) =>
        sessions.Find(place.Path) is { } session
            ? session.Languages.Actions.ProbeAsync(session.View, RangeOf(session.View, place), cancellationToken)
            : Task.FromResult<CodeActionKind?>(null);

    /// <inheritdoc/>
    public Task<IReadOnlyList<CodeAction>> FindAsync(CodePlace place, CancellationToken cancellationToken = default) =>
        sessions.Find(place.Path) is { } session
            ? session.Languages.Actions.FindAsync(session.View, RangeOf(session.View, place), cancellationToken)
            : Task.FromResult<IReadOnlyList<CodeAction>>([]);

    // The selected text, or else the line: an error is rarely where the caret is, and never far from it.
    private static SnapshotSpan RangeOf(EditorView view, CodePlace place) => place.SelectionLength > 0
        ? new SnapshotSpan(view.PointAt(place.SelectionStart), view.PointAt(place.SelectionStart + place.SelectionLength))
        : view.PointAt(place.Offset).GetContainingLine().Extent;
}
