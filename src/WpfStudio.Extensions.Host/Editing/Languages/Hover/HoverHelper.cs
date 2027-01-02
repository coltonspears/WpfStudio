using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensions.Host.Editing.Sessions;

namespace WpfStudio.Extensions.Host.Editing.Languages.Hover;

/// <summary>
/// Gives what extensions say about code to WpfStudio's hover information.
/// </summary>
/// <param name="sessions">The editors that extensions have something to do with.</param>
internal sealed class HoverHelper(IOpenSessions sessions) : IHoverHelper
{
    /// <inheritdoc/>
    public Task<IReadOnlyList<object>> DescribeAsync(CodePlace place, CancellationToken cancellationToken = default) =>
        sessions.Find(place.Path) is { } session
            ? session.Languages.Hovers.DescribeAsync(session.View, place.Offset, cancellationToken)
            : Task.FromResult<IReadOnlyList<object>>([]);
}
