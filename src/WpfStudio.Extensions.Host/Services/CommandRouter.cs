using System.ComponentModel.Design;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Runs commands by their ids or names: those of extensions, and WpfStudio's own.
/// </summary>
/// <param name="registry">The commands of extensions.</param>
/// <param name="commands">WpfStudio's own commands.</param>
/// <param name="messenger">Tells when a command fails.</param>
public sealed class CommandRouter(IContributionRegistry registry, IIdeCommands commands, IMessenger messenger)
{
    /// <summary>
    /// The commands of extensions.
    /// </summary>
    public IReadOnlyCollection<ContributedCommand> Contributed => registry.Commands;

    /// <summary>
    /// Runs a command by its id.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="argument">What the command gets.</param>
    /// <returns>True when there is such a command.</returns>
    public bool Run(CommandID id, string? argument)
    {
        var contributed = registry.FindCommand($"{id.Guid:D}:{id.ID}") ?? registry.Commands.FirstOrDefault(command => IsSame(command, id));

        return contributed is not null ? Start(contributed.Owner, contributed.RunAsync(argument)) : RunByName(CommandNames.Of(id), argument);
    }

    /// <summary>
    /// Runs a command by its name.
    /// </summary>
    /// <param name="name">The name, such as "File.SaveAll".</param>
    /// <param name="argument">What the command gets.</param>
    /// <returns>True when there is such a command.</returns>
    public bool RunByName(string? name, string? argument)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        if (FindByName(name) is { } contributed)
        {
            return Start(contributed.Owner, contributed.RunAsync(argument));
        }

        return commands.RunAsync(name, argument) is { } running && Start(name, running);
    }

    /// <summary>
    /// Whether a command of an extension or of WpfStudio has a name.
    /// </summary>
    /// <param name="name">The name, such as Edit.FormatDocument.</param>
    public bool Knows(string name) => FindByName(name) is not null || commands.CanRun(name) || CommandNames.IdOf(name) is not null;

    /// <summary>
    /// Whether a command can run now.
    /// </summary>
    /// <param name="name">The name.</param>
    public bool CanRun(string name) => FindByName(name) is { } contributed ? contributed.IsEnabled && contributed.IsVisible : commands.CanRun(name);

    /// <summary>
    /// The group and number of a command, with a colon between them. Empty when it has none here.
    /// </summary>
    /// <param name="name">The name.</param>
    public string IdOf(string name) => FindByName(name)?.Id ?? (CommandNames.IdOf(name) is { } id ? $"{id.Guid:D}:{id.ID}" : "");

    /// <summary>
    /// The shortcuts of a command of an extension.
    /// </summary>
    /// <param name="name">The name.</param>
    public IReadOnlyList<string> ShortcutsOf(string name) => FindByName(name)?.Shortcuts ?? [];

    private static bool IsSame(ContributedCommand command, CommandID id) =>
        command.Id.StartsWith(id.Guid.ToString("D"), StringComparison.OrdinalIgnoreCase)
        && command.Id.EndsWith($":{id.ID}", StringComparison.Ordinal);

    private ContributedCommand? FindByName(string name) => registry.Commands.FirstOrDefault(command => name.Equals(command.CanonicalName, StringComparison.OrdinalIgnoreCase));

    private bool Start(string owner, Task running)
    {
        _ = WatchAsync(owner, running);

        return true;
    }

    private async Task WatchAsync(string owner, Task running)
    {
        try
        {
            await running;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            messenger.Send(new ExtensionTroubleMessage(owner, error));
        }
    }
}
