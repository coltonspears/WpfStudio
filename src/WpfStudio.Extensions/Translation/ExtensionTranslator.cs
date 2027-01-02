using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Translation;

/// <summary>
/// Turns what an installed extension registers into what it adds to WpfStudio. Runs none of its code.
/// </summary>
public static class ExtensionTranslator
{
    /// <summary>
    /// Translates the saved index of an extension.
    /// </summary>
    public static ContributionSet Translate(ExtensionIndex index, IExtensionHandlers handlers)
    {
        var owner = index.Manifest.DisplayName;
        var tables = index.Menus.Select(menus => new CommandTableTranslator(owner, menus, handlers).Translate()).ToList();
        return new ContributionSet
        {
            Commands = [.. tables.SelectMany(table => table.Commands)],
            Placements = [.. tables.SelectMany(table => table.Placements)],
            Panes = [.. index.Registration.ToolWindows.Select(window => Translate(window, owner, handlers))],
            OptionsPages =
            [
                .. index.Registration.OptionsPages.Select(page => Translate(page, owner, handlers)),
                .. index.Settings
                    .Where(category => category.Settings.Any(setting => setting.Kind != SettingKind.Other))
                    .Select(category => Translate(category, owner, handlers))
            ]
        };
    }

    private static ContributedPane Translate(ToolWindowRegistration window, string owner, IExtensionHandlers handlers) =>
        new(PaneIds.Of(window.Id), TitleOf(window, owner), owner, SideOf(window), handlers.ForPane(window));

    private static ContributedOptionsPage Translate(OptionsPageRegistration page, string owner, IExtensionHandlers handlers)
    {
        // A category that starts with # is the number of a text that only Visual Studio can look up.
        var category = page.Category.Length == 0 || page.Category.StartsWith('#') ? owner : page.Category;
        var title = page.Name.Length == 0 || page.Name.StartsWith('#') ? "General" : page.Name;
        return new ContributedOptionsPage(page.Page.ToString("D"), category, title, owner, handlers.ForOptionsPage(page));
    }

    private static ContributedOptionsPage Translate(DeclaredCategory category, string owner, IExtensionHandlers handlers) =>
        new(category.Id, owner, category.Title == owner ? "General" : category.Title, owner, handlers.ForSettings(category));

    // The registration holds no title, so the class name stands in until the window has been opened once.
    private static string TitleOf(ToolWindowRegistration window, string owner)
    {
        var name = window.ClassName[(window.ClassName.LastIndexOf('.') + 1)..];
        foreach (var ending in new[] { "ToolWindowPane", "ToolWindow", "Pane", "Window" })
        {
            if (name.EndsWith(ending, StringComparison.Ordinal))
            {
                name = name[..^ending.Length];
                break;
            }
        }

        return name.Length == 0 ? owner : name;
    }

    private static PaneSide SideOf(ToolWindowRegistration window) => (window.Style, window.Orientation) switch
    {
        ("MDI", _)     => PaneSide.Document,
        (_, "Left")    => PaneSide.Left,
        (_, "Right")   => PaneSide.Right,
        _              => PaneSide.Bottom
    };
}
