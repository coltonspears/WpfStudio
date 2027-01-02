using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Packages;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Tests.Contributions;

public sealed class ExtensionTranslatorTests
{
    private const string Set = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
    private static readonly Guid Package = new("11111111-2222-3333-4444-555555555555");

    private readonly RecordingHandlers _handlers = new();

    [Fact]
    public void ACompiledTableFillsTheMenus()
    {
        var registry = Register(Index());

        var tools = MenuText.Of(registry.MenuAt(MenuPlaces.Tools));
        Assert.StartsWith("menu text, menu one [", tools, StringComparison.Ordinal);
        Assert.Contains("Button five", tools, StringComparison.Ordinal);
    }

    [Fact]
    public void AMenuThatIsOnlyInVisualStudioBecomesTheExtensionsMenu()
    {
        var unknown = new CommandKey(CommandSets.ShellMenus, 0x7ABC);
        var toUnknownGroup = new CommandButton(new CommandKey(Package, 1), unknown, 0, default, default, null, new CommandTexts("Lost"));
        var ownGroup = new CommandGroup(new CommandKey(Package, 2), unknown, 0);
        var toUnknownMenu = new CommandButton(new CommandKey(Package, 3), ownGroup.Key, 0, default, default, null, new CommandTexts("Also lost"));
        var table = new CommandTable { Groups = [ownGroup], Buttons = [toUnknownGroup, toUnknownMenu] };

        var registry = Register(Index() with { Menus = [new PackageMenus(Package, table)] });

        var extensions = MenuText.Of(registry.MenuAt(MenuPlaces.Extensions));
        Assert.Contains("Lost", extensions, StringComparison.Ordinal);
        Assert.Contains("Also lost", extensions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACommandRunsThroughItsPackageAndKeepsItsKeys()
    {
        var registry = Register(Index());
        var command = registry.Commands.Single(command => command.Title == "menu text");

        await command.RunAsync();

        Assert.Equal(["menu text"], _handlers.Ran);
        Assert.Equal(["Ctrl+Shift+K, J"], command.Shortcuts);
        Assert.True(command.Icon?.Width > 0);
        Assert.All(_handlers.Commands, source => Assert.Equal(Package, source.Package));
    }

    [Fact]
    public void ACatalogPictureBecomesOneOfOurIcons()
    {
        // The fixture's picture, 2712, is one that none of ours resembles.
        Assert.Null(Register(Index()).Commands.Single(command => command.Title == "Button five").Icon);
        Assert.Equal("Settings", CatalogIcons.GlyphOf(2767));
    }

    [Fact]
    public void ACommandThatStartsHiddenStaysHidden()
    {
        var registry = Register(Index());

        Assert.False(registry.FindCommand($"{Set}:{IdOf("B6")}")?.IsVisible);
        Assert.Single(_handlers.Commands.Single(command => command.Button.Key.Id == IdOf("B6")).ShownIn);
    }

    [Fact]
    public void WindowsAndOptionPagesAreTranslated()
    {
        var window = new ToolWindowRegistration(Guid.NewGuid(), Package, "Sample.ResultsToolWindow", "Tabbed", null, "Right", false, []);
        var page = new OptionsPageRegistration("Sample", "General", Package, Guid.NewGuid());
        var registry = Register(Index() with { Registration = new ExtensionRegistration { ToolWindows = [window], OptionsPages = [page] } });

        var pane = Assert.Single(registry.Panes);
        Assert.Equal("Results", pane.Title);
        Assert.Equal(PaneSide.Right, pane.Side);
        Assert.True(PaneIds.IsOfExtension(pane.Id));
        Assert.Equal("Sample", Assert.Single(registry.OptionsPages).Category);
    }

    [Theory]
    [InlineData("&File", "File")]
    [InlineData("Save && close", "Save & close")]
    [InlineData("Plain", "Plain")]
    [InlineData("End&", "End&")]
    public void TitlesLoseTheirAccessKey(string text, string expected) => Assert.Equal(expected, MenuTitle.Plain(text));

    private static int IdOf(string name)
    {
        var table = Table();
        return table.KeyNames.Single(pair => pair.Value.EndsWith(name, StringComparison.Ordinal) && pair.Key.Set == new Guid(Set)).Key.Id;
    }

    private static CommandTable Table() =>
        CommandTableReader.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Menus", "Data", "every-kind.cto")));

    private static ExtensionIndex Index() => new()
    {
        Manifest = new VsixManifest { Id = "Sample", Version = "1.0", DisplayName = "Sample", Publisher = "Test" },
        Menus = [new PackageMenus(Package, Table())]
    };

    private ContributionRegistry Register(ExtensionIndex index)
    {
        var registry = new ContributionRegistry(new WeakReferenceMessenger());
        registry.Add(ExtensionTranslator.Translate(index, _handlers));
        return registry;
    }
}
