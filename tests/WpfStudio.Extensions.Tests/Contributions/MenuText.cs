using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.Extensions.Tests.Contributions;

/// <summary>
/// Writes a menu as one line of text, for a test to compare.
/// </summary>
internal static class MenuText
{
    public static string Of(IEnumerable<MenuNode> nodes) => string.Join(", ", nodes.Select(Of));

    private static string Of(MenuNode node) => node switch
    {
        CommandNode command => command.Command.Title,
        SubmenuNode submenu => $"{submenu.Menu.Title} [{Of(submenu.Items)}]",
        _                   => "|"
    };
}
