using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Runs one entry of a menu that a package fills while it runs. All entries share one command, which is told which is meant.
/// </summary>
/// <param name="package">The package.</param>
/// <param name="list">The command behind the whole list.</param>
/// <param name="id">The entry's number.</param>
internal sealed class ListItemHandler(RunningPackage package, OleMenuCommand list, int id) : ICommandHandler
{
    /// <inheritdoc/>
    public void Refresh(ContributedCommand command)
    {
        list.MatchedCommandId = id;
        list.Query();
        command.Title = MenuTitle.Plain(list.CurrentText ?? "");
        command.IsVisible = list.Visible;
        command.IsEnabled = list.Enabled;
        command.IsChecked = list.Checked;
    }

    /// <inheritdoc/>
    public async System.Threading.Tasks.Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default)
    {
        await package.StartAsync(cancellationToken);
        list.MatchedCommandId = id;
        list.Invoke(argument);
    }
}
