using Microsoft.Extensions.DependencyInjection;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// Opens a pane from the View menu.
/// </summary>
/// <param name="services">The extension's services.</param>
/// <param name="pane">The pane's id.</param>
internal sealed class ShowPaneCommand(IServiceProvider services, string pane) : ICommandHandler
{
    /// <inheritdoc/>
    public Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default)
    {
        services.GetRequiredService<IIdePanes>().Show(pane);

        return Task.CompletedTask;
    }
}
