using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Menus;

namespace WpfStudio.Extensions.Translation;

/// <summary>
/// Which of WpfStudio's menus stands in for each of Visual Studio's. The numbers are those that the MIT-licensed
/// VSGlobals.vsct of VsixCommunity/Community.VisualStudio.VSCT publishes.
/// </summary>
public static class ShellMenus
{
    // Groups that extensions put commands into directly, and the menu each belongs to.
    private static readonly Dictionary<int, string> Groups = new()
    {
        [0x010F] = MenuPlaces.File,
        [0x0110] = MenuPlaces.File,
        [0x0111] = MenuPlaces.File,
        [0x0112] = MenuPlaces.File,
        [0x0119] = MenuPlaces.File,
        [0x0124] = MenuPlaces.File,
        [0x0128] = MenuPlaces.Edit,
        [0x0129] = MenuPlaces.Edit,
        [0x012A] = MenuPlaces.Edit,
        [0x012B] = MenuPlaces.Edit,
        [0x012C] = MenuPlaces.Edit,
        [0x012D] = MenuPlaces.Edit,
        [0x012E] = MenuPlaces.Edit,
        [0x012F] = MenuPlaces.Edit,
        [0x0130] = MenuPlaces.View,
        [0x0132] = MenuPlaces.View,
        [0x0133] = MenuPlaces.View,
        [0x0134] = MenuPlaces.View,
        [0x0135] = MenuPlaces.View,
        [0x0136] = MenuPlaces.View,
        [0x0137] = MenuPlaces.View,
        [0x0720] = MenuPlaces.View,
        [0x0721] = MenuPlaces.View,
        [0x0722] = MenuPlaces.View,
        [0x0723] = MenuPlaces.View,
        [0x0724] = MenuPlaces.View,
        [0x019E] = MenuPlaces.View,
        [0x019F] = MenuPlaces.View,
        [0x01A0] = MenuPlaces.View,
        [0x01A1] = MenuPlaces.View,
        [0x01A2] = MenuPlaces.View,
        [0x01A3] = MenuPlaces.View,
        [0x01A4] = MenuPlaces.View,
        [0x0280] = MenuPlaces.Build,
        [0x0281] = MenuPlaces.Build,
        [0x0282] = MenuPlaces.Build,
        [0x0283] = MenuPlaces.Build,
        [0x0158] = MenuPlaces.Tools,
        [0x0159] = MenuPlaces.Tools,
        [0x015A] = MenuPlaces.Tools,
        [0x015B] = MenuPlaces.Tools,
        [0x015C] = MenuPlaces.Tools,
        [0x015F] = MenuPlaces.Tools,
        [0x0160] = MenuPlaces.Window,
        [0x0161] = MenuPlaces.Window,
        [0x0162] = MenuPlaces.Window,
        [0x0163] = MenuPlaces.Window,
        [0x0164] = MenuPlaces.Window,
        [0x016A] = MenuPlaces.Help,
        [0x016B] = MenuPlaces.Help,
        [0x016D] = MenuPlaces.Help,

        // The menu bar itself. An extension's own top menu goes into the Extensions menu, as in Visual Studio since 2019.
        [0x0101] = MenuPlaces.Extensions,
        [0x0102] = MenuPlaces.Extensions,
        [0x0103] = MenuPlaces.Extensions,
        [0x0105] = MenuPlaces.Extensions,
        [0x0109] = MenuPlaces.Extensions,

        [0x01C0] = MenuPlaces.EditorContext,
        [0x01C2] = MenuPlaces.EditorContext,
        [0x01C3] = MenuPlaces.EditorContext,
        [0x01C4] = MenuPlaces.EditorContext,
        [0x01C5] = MenuPlaces.EditorContext,
        [0x01C6] = MenuPlaces.EditorContext,
        [0x02B0] = MenuPlaces.EditorContext,
        [0x02B1] = MenuPlaces.EditorContext,
        [0x02B2] = MenuPlaces.EditorContext,
        [0x02B3] = MenuPlaces.EditorContext,
        [0x02B5] = MenuPlaces.EditorContext,
        [0x02D0] = MenuPlaces.EditorContext,
        [0x02D1] = MenuPlaces.EditorContext,
        [0x02D2] = MenuPlaces.EditorContext,

        [0x0202] = MenuPlaces.ProjectContext,
        [0x0203] = MenuPlaces.ProjectContext,
        [0x0204] = MenuPlaces.ProjectContext,
        [0x0205] = MenuPlaces.ProjectContext,
        [0x0206] = MenuPlaces.ProjectContext,
        [0x0207] = MenuPlaces.ProjectContext,
        [0x0213] = MenuPlaces.ProjectContext,
        [0x0214] = MenuPlaces.ProjectContext,
        [0x0216] = MenuPlaces.ProjectContext,
        [0x0237] = MenuPlaces.ProjectContext,
        [0x0266] = MenuPlaces.ProjectContext,
        [0x02A0] = MenuPlaces.ProjectContext,
        [0x02A1] = MenuPlaces.ProjectContext,

        [0x0208] = MenuPlaces.FileContext,
        [0x0209] = MenuPlaces.FileContext,
        [0x020A] = MenuPlaces.FileContext,
        [0x020B] = MenuPlaces.FileContext,
        [0x020C] = MenuPlaces.FileContext,
        [0x020E] = MenuPlaces.FileContext,
        [0x020F] = MenuPlaces.FileContext,
        [0x02A2] = MenuPlaces.FileContext,

        [0x0230] = MenuPlaces.FolderContext,
        [0x0267] = MenuPlaces.FolderContext,
        [0x02A3] = MenuPlaces.FolderContext,

        [0x0215] = MenuPlaces.SolutionContext,
        [0x0217] = MenuPlaces.SolutionContext,
        [0x0218] = MenuPlaces.SolutionContext,
        [0x0219] = MenuPlaces.SolutionContext,
        [0x021B] = MenuPlaces.SolutionContext,
        [0x021C] = MenuPlaces.SolutionContext,
        [0x021D] = MenuPlaces.SolutionContext,
        [0x021E] = MenuPlaces.SolutionContext,
        [0x021F] = MenuPlaces.SolutionContext,
        [0x0233] = MenuPlaces.SolutionContext,
        [0x0265] = MenuPlaces.SolutionContext
    };

    private static readonly Dictionary<int, string> Menus = new()
    {
        [0x0080] = MenuPlaces.File,
        [0x0081] = MenuPlaces.Edit,
        [0x0082] = MenuPlaces.View,
        [0x0083] = MenuPlaces.Build,
        [0x0085] = MenuPlaces.Tools,
        [0x0086] = MenuPlaces.Window,
        [0x0088] = MenuPlaces.Help,
        [0x0089] = MenuPlaces.Debug,
        [0x008A] = MenuPlaces.Code,
        [0x008C] = MenuPlaces.Build,
        [0x008F] = MenuPlaces.Code,
        [0x0091] = MenuPlaces.Extensions,
        [0x0000] = MenuPlaces.Extensions,
        [0x0001] = MenuPlaces.Toolbar,
        [0x000D] = MenuPlaces.Toolbar,
        [0x000E] = MenuPlaces.Toolbar,
        [0x0402] = MenuPlaces.ProjectContext,
        [0x040D] = MenuPlaces.EditorContext,
        [0x0413] = MenuPlaces.SolutionContext,
        [0x0415] = MenuPlaces.SolutionContext,
        [0x0416] = MenuPlaces.SolutionContext,
        [0x0418] = MenuPlaces.ProjectContext,
        [0x0419] = MenuPlaces.FileContext,
        [0x042B] = MenuPlaces.TabContext,
        [0x0430] = MenuPlaces.FileContext,
        [0x0431] = MenuPlaces.FolderContext
    };

    /// <summary>
    /// The place a menu of Visual Studio has here, or null when there is none.
    /// </summary>
    public static string? PlaceOfMenu(CommandKey menu) => menu.Set == CommandSets.ShellMenus ? Menus.GetValueOrDefault(menu.Id) : null;

    /// <summary>
    /// The place a group of Visual Studio's own has here, or null when there is none.
    /// </summary>
    public static string? PlaceOfGroup(CommandKey group) => group.Set == CommandSets.ShellMenus ? Groups.GetValueOrDefault(group.Id) : null;
}
