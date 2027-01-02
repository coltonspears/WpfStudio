using System.Xml.Linq;
using WpfStudio.Extensions.Menus;

namespace WpfStudio.Extensions.Tests.Menus;

public sealed class CommandTableReaderTests
{
    private static readonly Guid Set = new("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Theory]
    [InlineData("every-kind")]
    [InlineData("small")]
    public void ReadCompiledTableHoldsEveryItemOfItsSource(string name)
    {
        var source = XDocument.Load(DataFile($"{name}.vsct"));
        var table = ReadTable(name);

        Assert.Equal(Ids(source, "Menu"), table.Menus.Select(menu => NameOf(table, menu.Key)).Order());
        Assert.Equal(Ids(source, "Group"), table.Groups.Select(group => NameOf(table, group.Key)).Order());
        Assert.Equal(Ids(source, "Button"), table.Buttons.Select(button => NameOf(table, button.Key)).Order());
        Assert.Equal(Ids(source, "Combo"), table.Combos.Select(combo => NameOf(table, combo.Key)).Order());
        Assert.Equal(Ids(source, "CommandPlacement"), table.Placements.Select(placement => NameOf(table, placement.Key)).Order());
        Assert.Equal(Ids(source, "VisibilityItem"), table.Visibilities.Select(rule => NameOf(table, rule.Key)).Order());
        Assert.Equal(Ids(source, "KeyBinding"), table.KeyBindings.Select(binding => NameOf(table, binding.Key)).Order());
        Assert.Equal(Ids(source, "UsedCommand"), table.UsedCommands.Select(command => NameOf(table, command)).Order());
    }

    [Theory]
    [InlineData("M1", CommandMenuKind.Menu)]
    [InlineData("M2", CommandMenuKind.MenuController)]
    [InlineData("M3", CommandMenuKind.Toolbar)]
    [InlineData("M4", CommandMenuKind.Context)]
    [InlineData("M5", CommandMenuKind.ToolWindowToolbar)]
    [InlineData("M6", CommandMenuKind.MenuControllerLatched)]
    public void ReadMenuHasItsKind(string id, CommandMenuKind kind)
    {
        var table = ReadTable("every-kind");

        Assert.Equal(kind, table.Menus.Single(menu => NameOf(table, menu.Key) == id).Kind);
    }

    [Theory]
    [InlineData("B1", CommandButtonKind.Button, CommandFlags.None)]
    [InlineData("B2", CommandButtonKind.MenuButton, CommandFlags.TextChanges)]
    [InlineData("B3", CommandButtonKind.SplitDropDown, CommandFlags.CommandWellOnly)]
    [InlineData("B4", CommandButtonKind.Swatch, CommandFlags.DynamicItemStart)]
    [InlineData("B5", CommandButtonKind.Button, CommandFlags.DefaultDisabled | CommandFlags.IconIsMoniker)]
    [InlineData("B6", CommandButtonKind.Button, CommandFlags.AllowParams | CommandFlags.DefaultInvisible | CommandFlags.DynamicVisibility)]
    [InlineData("B7", CommandButtonKind.Button, CommandFlags.TextOnly)]
    [InlineData("B8", CommandButtonKind.Button, CommandFlags.Pict | CommandFlags.DontCache)]
    public void ReadButtonHasItsKindAndFlags(string id, CommandButtonKind kind, CommandFlags flags)
    {
        var table = ReadTable("every-kind");
        var button = table.Buttons.Single(button => NameOf(table, button.Key) == id);

        Assert.Equal(kind, button.Kind);
        Assert.Equal(flags, button.Flags);
    }

    [Fact]
    public void ReadButtonHasAllItsTextsAndItsPlace()
    {
        var button = ReadTable("every-kind").Buttons.Single(button => button.Key == new CommandKey(Set, 0x101));

        Assert.Equal(new CommandTexts("&Button one", "menu text", "tip", "command name", "canon.name", "loc.canon"), button.Texts);
        Assert.Equal(new CommandKey(Set, 0x1101), button.Parent);
        Assert.Equal(0x101, button.Priority);
    }

    [Fact]
    public void ReadButtonWithoutParentOrIconHasNeither()
    {
        var button = ReadTable("every-kind").Buttons.Single(button => button.Key == new CommandKey(Set, 0x106));

        Assert.Null(button.Parent);
        Assert.Null(button.Icon);
    }

    [Fact]
    public void ReadComboHasItsListAndWidth()
    {
        var combo = ReadTable("every-kind").Combos.Single(combo => combo.Key == new CommandKey(Set, 0x202));

        Assert.Equal(CommandComboKind.DynamicCombo, combo.Kind);
        Assert.Equal(0x212, combo.ListCommandId);
        Assert.Equal(140, combo.Width);
    }

    [Theory]
    [InlineData(0x101, 'K', KeyStrokeModifiers.Control | KeyStrokeModifiers.Shift, 'J')]
    [InlineData(0x102, 0x74, KeyStrokeModifiers.Alt, 0)]
    [InlineData(0x103, '1', KeyStrokeModifiers.Control | KeyStrokeModifiers.Alt, 0)]
    [InlineData(0x105, 0xBC, KeyStrokeModifiers.Control, 0)]
    public void ReadKeyBindingHasItsKeys(int id, int key, KeyStrokeModifiers modifiers, int second)
    {
        var binding = ReadTable("every-kind").KeyBindings.Single(binding => binding.Key == new CommandKey(Set, id));

        Assert.Equal(new KeyStroke(key, modifiers), binding.First);
        Assert.Equal(second, binding.Second?.VirtualKey ?? 0);
        Assert.Equal(CommandKeyBinding.Everywhere, binding.Editor);
    }

    [Fact]
    public void ReadIconsGivesTheSamePicture()
    {
        var strip = Assert.Single(ReadTable("every-kind").Icons);
        using var file = new MemoryStream(strip.ToBitmapFile());
        var picture = System.Windows.Media.Imaging.BitmapFrame.Create(file, default, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);

        Assert.Equal([1, 2], strip.Ids);
        Assert.Equal((32, 16), (picture.PixelWidth, picture.PixelHeight));
        Assert.Equal((16, 16), (strip.CellWidth, strip.CellHeight));
    }

    [Fact]
    public void ReadOtherDataSaysItIsNoTable() => Assert.Throws<InvalidCommandTableException>(() => CommandTableReader.Read(new byte[100]));

    [Fact]
    public void ReadDamagedTableFailsWithoutCrashing()
    {
        var data = File.ReadAllBytes(DataFile("every-kind.cto"));
        var random = new Random(7);
        for (var round = 0; round < 300; round++)
        {
            var damaged = data.ToArray();
            damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            try
            {
                CommandTableReader.Read(damaged);
            }
            catch (InvalidCommandTableException)
            {
            }
        }
    }

    private static IEnumerable<string> Ids(XDocument source, string element) => source
        .Descendants()
        .Where(item => item.Name.LocalName == element)
        .Select(item => item.Attribute("id")?.Value ?? "")
        .Order();

    private static string NameOf(CommandTable table, CommandKey key) => table.KeyNames[key];

    private static CommandTable ReadTable(string name) => CommandTableReader.Read(File.ReadAllBytes(DataFile($"{name}.cto")));

    private static string DataFile(string name) => Path.Combine(AppContext.BaseDirectory, "Menus", "Data", name);
}
