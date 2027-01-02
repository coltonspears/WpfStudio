using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Loading;
using WpfStudio.Extensions.Installed;

namespace WpfStudio.Extensions.Host.Generators;

/// <summary>
/// The menu Custom tool of a file in the Solution Explorer: runs the file's tool, and chooses one of those that extensions bring.
/// </summary>
/// <param name="generators">The tools.</param>
/// <param name="settings">What projects say about their files.</param>
/// <param name="workspace">The open solution.</param>
/// <param name="tools">Runs tools.</param>
/// <param name="registry">Takes the menu.</param>
internal sealed class CustomToolMenu(IGeneratorTable generators, IIdeCustomTools settings, IIdeWorkspace workspace, ICustomTools tools, IContributionRegistry registry) : IListCommandHandler, IExtensionListener
{
    private const string MenuId = "wpfstudio.customTool";
    private const string NoTool = MenuId + ".none";
    private const string RunTool = MenuId + ".run";
    private const string SubmenuId = MenuId + ".menu";
    private const string Owner = "WpfStudio";

    private bool _isAdded;

    /// <inheritdoc/>
    public void Add(ExtensionIndex extension, ExtensionLoadContext context)
    {
        if (_isAdded || extension.Registration.Generators.Count == 0)
        {
            return;
        }

        _isAdded = true;
        registry.Add(new ContributionSet
        {
            Placements =
            [
                new PlacedMenu(new MenuSlot(MenuPlaces.FileContext, MenuId, 900, 0), new ContributedMenu(SubmenuId, "Custom tool", Owner)),
                new PlacedCommand(new MenuSlot(SubmenuId, MenuId, 0, 0), new ContributedCommand(MenuId, Owner, this))
            ]
        });
    }

    /// <inheritdoc/>
    public void Refresh(ContributedCommand command)
    {
        // The entries are made anew each time the menu opens.
    }

    /// <inheritdoc/>
    public IReadOnlyList<ContributedCommand> Expand(ContributedCommand command)
    {
        if (Selected() is not { } selected)
        {
            return [];
        }

        var names = generators.NamesFor(selected.Project);
        if (names.Count == 0)
        {
            return [];
        }

        var current = settings.Find(selected.Project, selected.File).Name;

        return
        [
            new ContributedCommand(RunTool, Owner, this) { Title = "Run now", IsEnabled = names.Contains(current, StringComparer.OrdinalIgnoreCase) },
            new ContributedCommand(NoTool, Owner, this) { Title = "None", IsChecked = current is null },
            .. names.Select(name => new ContributedCommand($"{MenuId}:{name}", Owner, this) { Title = name, IsChecked = name.Equals(current, StringComparison.OrdinalIgnoreCase) })
        ];
    }

    /// <inheritdoc/>
    public async Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default)
    {
        if (Selected() is not { } selected)
        {
            return;
        }

        if (command.Id != RunTool)
        {
            await settings.SetAsync(selected.Project, selected.File, command.Id == NoTool ? null : command.Title);
        }

        await tools.RunAsync(selected.File, cancellationToken);
    }

    private SelectedFile? Selected() => workspace.SelectedPath is { } file && workspace.Solution?.ProjectOf(file) is { } project && file != project.Path
        ? new SelectedFile(project.Path, file)
        : null;

    private sealed record SelectedFile(string Project, string File);
}
