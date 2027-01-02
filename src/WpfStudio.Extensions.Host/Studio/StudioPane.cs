using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// Makes the content of a pane when it opens.
/// </summary>
/// <param name="make">Makes the view.</param>
internal sealed class StudioPane(Func<object> make) : IPaneHandler
{
    /// <inheritdoc/>
    public Task<object> CreateAsync(ContributedPane pane, CancellationToken cancellationToken = default) => Task.FromResult(make());
}
