using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Shows a window that its package has already made.
/// </summary>
/// <param name="window">The window.</param>
internal sealed class OpenedPaneHandler(WindowPane window) : IPaneHandler
{
    /// <inheritdoc/>
    public Task<object> CreateAsync(ContributedPane pane, CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.FromResult(ToolWindowHandler.ContentOf(window));
}
