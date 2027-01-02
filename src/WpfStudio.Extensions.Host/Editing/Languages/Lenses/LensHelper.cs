using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensions.Host.Editing.Sessions;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lenses;

/// <summary>
/// Gives what extensions say about declarations to the rows that WpfStudio has above them.
/// </summary>
/// <param name="sessions">The editors that extensions have something to do with.</param>
internal sealed class LensHelper(IOpenSessions sessions) : ILensHelper
{
    /// <inheritdoc/>
    public Task<IReadOnlyList<ElementLens>> FindAsync(string path, IReadOnlyList<CodeElement> elements, CancellationToken cancellationToken = default) =>
        sessions.Find(path) is { } session
            ? session.Languages.Lenses.Of(session.View, path).FindAsync(elements, cancellationToken)
            : Task.FromResult<IReadOnlyList<ElementLens>>([]);
}
