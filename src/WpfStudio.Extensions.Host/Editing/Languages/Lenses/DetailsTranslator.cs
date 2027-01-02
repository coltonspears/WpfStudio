using System.ComponentModel.Design;
using System.Windows;
using Microsoft.VisualStudio.Language.CodeLens.Remoting;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lenses;

/// <summary>
/// Turns what an extension tells more about a declaration into what WpfStudio shows.
/// </summary>
/// <param name="view">The editor.</param>
/// <param name="services">Draws descriptions and runs commands.</param>
internal sealed class DetailsTranslator(EditorView view, LensServices services)
{
    /// <summary>
    /// Translates it.
    /// </summary>
    /// <param name="details">What the extension tells.</param>
    public LensDetails Translate(CodeLensDetailsDescriptor details)
    {
        var headers = details.Headers?.ToList() ?? [];
        var shown = Enumerable.Range(0, headers.Count)
            .Where(index => headers[index].IsVisible)
            .ToList();

        return new LensDetails(
            [.. shown.Select(index => new LensColumn(headers[index].DisplayName ?? headers[index].UniqueName ?? "", headers[index].Width))],
            [.. (details.Entries ?? []).Select(entry => Translate(entry, shown))])
        {
            Drawings = [.. (details.CustomData ?? []).Select(data => services.Elements.CreateViewElement<UIElement>(view, data)).OfType<object>()],
            Commands = [.. (details.PaneNavigationCommands ?? []).Select(Translate)]
        };
    }

    private LensEntry Translate(CodeLensDetailEntryDescriptor entry, IReadOnlyList<int> shown)
    {
        var fields = entry.Fields?.ToList() ?? [];

        return new LensEntry([.. shown.Select(index => index < fields.Count ? fields[index].Text ?? "" : "")], entry.NavigationCommand is { } command ? () => Run(command, entry.NavigationCommandArgs) : null)
        {
            ToolTip = entry.Tooltip
        };
    }

    private LensCommand Translate(CodeLensDetailPaneCommand command) => new(command.CommandDisplayName ?? "", () => Run(command.CommandId, command.CommandArgs));

    private void Run(CodeLensDetailEntryCommand? command, IEnumerable<object>? arguments)
    {
        var argument = arguments?.FirstOrDefault()?.ToString();
        var hasRun = command is { CommandSet: { } group, CommandId: { } number } && services.Router.Run(new CommandID(group, number), argument);
        if (!hasRun)
        {
            services.Router.RunByName(command?.CommandName, argument);
        }
    }
}
