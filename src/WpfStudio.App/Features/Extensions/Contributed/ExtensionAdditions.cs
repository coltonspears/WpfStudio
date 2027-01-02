using WpfStudio.App.Features.Extensions.Editors;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.Features.Extensions.Themes;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// Everything that extensions add to the window.
/// </summary>
/// <param name="Commands">The commands, and the menus and toolbar that show them.</param>
/// <param name="Panes">The panes.</param>
/// <param name="Options">The pages of settings.</param>
/// <param name="InfoBars">The messages across the top of the window.</param>
/// <param name="Themes">The color themes.</param>
/// <param name="Problems">What they found in the code.</param>
/// <param name="Editors">The editors that they can change.</param>
/// <param name="CodeHelp">What they know about code.</param>
public sealed record ExtensionAdditions(
    ContributedCommandsViewModel Commands,
    ExtensionPanesViewModel Panes,
    ExtensionOptionsViewModel Options,
    InfoBarsViewModel InfoBars,
    ExtensionThemesViewModel Themes,
    ExtensionProblems Problems,
    IShownEditors Editors,
    ICodeHelp CodeHelp);
