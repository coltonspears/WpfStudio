using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Runs a command of a package. Until the package has started, the command shows as its command table says.
/// </summary>
/// <param name="package">The package.</param>
/// <param name="command">The command in the package's command table.</param>
/// <param name="menu">Answers first while a menu of the extension is open.</param>
public sealed class PackageCommandHandler(RunningPackage package, PackageCommand command, MenuTarget menu) : IListCommandHandler
{
    // A list that never says it has ended would otherwise fill the menu for ever.
    private const int LongestList = 200;

    private readonly CommandID _id = new(command.Button.Key.Set, (int)command.Button.Key.Id);

    /// <inheritdoc/>
    public void Refresh(ContributedCommand contributed)
    {
        if (menu.Find(command.Button) is { } own)
        {
            own.Refresh(contributed);

            return;
        }

        if (package.FindCommand(_id) is { } running)
        {
            Show(running, contributed);

            return;
        }

        var flags = command.Button.Flags;
        contributed.IsVisible = command.ShownIn.Count > 0
            ? command.ShownIn.Any(context => UIContext.FromUIContextGuid(context).IsActive)
            : !flags.HasFlag(CommandFlags.DefaultInvisible);
        // A package that is running and never added the command doesn't want it to work.
        contributed.IsEnabled = package.Package is null && !flags.HasFlag(CommandFlags.DefaultDisabled);
    }

    /// <inheritdoc/>
    public async System.Threading.Tasks.Task RunAsync(ContributedCommand contributed, string? argument, CancellationToken cancellationToken = default)
    {
        if (menu.Find(command.Button) is { } own)
        {
            await own.RunAsync(contributed, argument, cancellationToken);

            return;
        }

        await package.StartAsync(cancellationToken);
        if (package.FindCommand(_id) is not { } running)
        {
            throw new InvalidOperationException($"{package.Extension} started, but it did not set up this command.");
        }

        (running as OleMenuCommand)?.Query();
        if (running is { Enabled: true, Supported: true })
        {
            running.Invoke(argument ?? "");
        }

        Show(running, contributed);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ContributedCommand> Expand(ContributedCommand contributed)
    {
        if (!command.Button.Flags.HasFlag(CommandFlags.DynamicItemStart))
        {
            return [contributed];
        }

        var items = Enumerable.Range(0, LongestList)
            .Select(EntryAt)
            .TakeWhile(handler => handler is not null)
            .Select((handler, number) => NewEntry(contributed, handler, number))
            .ToList();

        return items.Count == 0 ? [contributed] : items;
    }

    private static ContributedCommand NewEntry(ContributedCommand list, ICommandHandler? handler, int number)
    {
        var entry = new ContributedCommand($"{list.Id}:{number}", list.Owner, handler ?? throw new ArgumentNullException(nameof(handler)))
        {
            IsInPalette = false
        };
        entry.Refresh();

        return entry;
    }

    private static void Show(MenuCommand running, ContributedCommand contributed)
    {
        if (running is OleMenuCommand changing)
        {
            changing.Query();
            if (!string.IsNullOrEmpty(changing.CurrentText))
            {
                contributed.Title = MenuTitle.Plain(changing.CurrentText);
            }
        }

        contributed.IsVisible = running.Visible && running.Supported;
        contributed.IsEnabled = running.Enabled;
        contributed.IsChecked = running.Checked;
    }

    private ICommandHandler? EntryAt(int number)
    {
        if (menu.Find(command.Button, number) is { } own)
        {
            return own;
        }

        return package.FindCommand(_id) is OleMenuCommand first && first.DynamicItemMatch(_id.ID + number)
            ? new ListItemHandler(package, first, _id.ID + number)
            : null;
    }
}
