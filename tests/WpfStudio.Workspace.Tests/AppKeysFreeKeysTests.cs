using WpfStudio.Workspace.AppKeys;

namespace WpfStudio.Workspace.Tests;

/// <summary>The free-shortcut grid: which of A–Z, 0–9 and F1–F12 a window's bindings, menus, access keys and controls leave free.</summary>
public sealed class AppKeysFreeKeysTests
{
    private const string Ns = AppKeysScannerTests.Ns;
    private const string MainPath = "C:/Shop/MainWindow.xaml";
    private const string OtherPath = "C:/Shop/OtherWindow.xaml";

    private static Task<AppKeysMap> MapAsync() => AppKeysScannerTests.MapAsync(new Dictionary<string, string>
    {
        [MainPath] = $$"""
            <Window x:Class="Shop.MainWindow" {{Ns}}>
              <Window.InputBindings>
                <KeyBinding Gesture="Ctrl+S" Command="{Binding SaveCommand}" />
                <KeyBinding Gesture="F5" Command="{Binding RefreshCommand}" />
              </Window.InputBindings>
              <DockPanel>
                <Menu><MenuItem Header="_File"><MenuItem Header="_Print" InputGestureText="Ctrl+P" /></MenuItem></Menu>
                <TextBox />
              </DockPanel>
            </Window>
            """,
        [OtherPath] = $$"""
            <Window x:Class="Shop.OtherWindow" {{Ns}}>
              <Window.InputBindings><KeyBinding Gesture="Ctrl+K" Command="{Binding KillCommand}" /></Window.InputBindings>
            </Window>
            """,
    });

    private static AppKeysKeyState Key(IReadOnlyList<AppKeysKeyState> grid, string label) => grid.Single(key => key.Label == label);

    [Fact]
    public async Task TheGridHasLettersDigitsAndFunctionKeys()
    {
        var grid = AppKeysFreeKeys.Grid(await MapAsync(), null, null, AppKeysModifiers.Control);

        Assert.Equal(48, grid.Count);
        Assert.Equal(["A", "Z", "0", "9", "F1", "F12"], new[] { grid[0], grid[25], grid[26], grid[35], grid[36], grid[47] }.Select(key => key.Label));
        Assert.All(grid, key => Assert.Equal(AppKeysModifiers.Control, key.Gesture.Modifiers));
    }

    [Fact]
    public async Task WithCtrlTheWindowsBindingsMenusAndControlsAreShown()
    {
        var map = await MapAsync();
        var grid = AppKeysFreeKeys.Grid(map, null, MainPath, AppKeysModifiers.Control);

        var save = Key(grid, "S");
        Assert.Equal(AppKeysKeyUse.Taken, save.Use);
        Assert.Equal("Ctrl+S: taken by SaveCommand (MainWindow.xaml:3).", save.Tip);
        Assert.Equal(AppKeysKeyUse.MenuTextOnly, Key(grid, "P").Use);
        Assert.Equal(AppKeysKeyUse.HandledByControl, Key(grid, "Z").Use);
        Assert.Contains("text box", Key(grid, "Z").Tip, StringComparison.Ordinal);
        Assert.Equal(AppKeysKeyUse.HandledByControl, Key(grid, "A").Use);
        // Ctrl+K is bound only in the other window.
        Assert.True(Key(grid, "K").IsFree);
        Assert.Equal("Ctrl+K is free in MainWindow. Copy it to get a KeyBinding for it.", Key(grid, "K").Tip);
        Assert.True(Key(grid, "F4").IsFree);

        // The whole project: Ctrl+K is taken there.
        Assert.Equal(AppKeysKeyUse.Taken, Key(AppKeysFreeKeys.Grid(map, null, null, AppKeysModifiers.Control), "K").Use);
    }

    [Fact]
    public async Task WithoutModifiersLettersAreRefusedAndF10IsReserved()
    {
        var grid = AppKeysFreeKeys.Grid(await MapAsync(), null, MainPath, AppKeysModifiers.None);

        Assert.All(grid.Take(36), key => Assert.Equal(AppKeysKeyUse.NotAllowed, key.Use));
        Assert.Equal(AppKeysKeyUse.Taken, Key(grid, "F5").Use);
        Assert.Equal(AppKeysKeyUse.Reserved, Key(grid, "F10").Use);
        Assert.True(Key(grid, "F2").IsFree);
        Assert.Equal(AppKeysKeyUse.NotAllowed, Key(AppKeysFreeKeys.Grid(await MapAsync(), null, MainPath, AppKeysModifiers.Shift), "Q").Use);
    }

    [Fact]
    public async Task WithAltAccessKeysAndAltF4AreTaken()
    {
        var grid = AppKeysFreeKeys.Grid(await MapAsync(), null, MainPath, AppKeysModifiers.Alt);

        Assert.Equal(AppKeysKeyUse.AccessKey, Key(grid, "F").Use);
        Assert.Contains("menu item \"File\"", Key(grid, "F").Tip, StringComparison.Ordinal);
        Assert.Equal(AppKeysKeyUse.Reserved, Key(grid, "F4").Use);
        Assert.True(Key(grid, "Q").IsFree);
    }

    [Fact]
    public async Task AWindowWithATextBoxAndNoKeysStillTakesItsKeysInTheProjectsGrid()
    {
        const string NotesPath = "C:/Shop/NotesWindow.xaml";
        var map = await AppKeysScannerTests.MapAsync(new Dictionary<string, string>
        {
            [OtherPath] = $$"""
                <Window x:Class="Shop.OtherWindow" {{Ns}}>
                  <Window.InputBindings><KeyBinding Gesture="Ctrl+K" Command="{Binding KillCommand}" /></Window.InputBindings>
                </Window>
                """,
            [NotesPath] = $$"""<Window x:Class="Shop.NotesWindow" {{Ns}}><TextBox AcceptsReturn="True" /></Window>""",
        });

        // The notes window has no keys, so it is not one of the roots to choose, but its text box still takes Ctrl+Z.
        Assert.DoesNotContain(map.Roots, root => root.Key == NotesPath);
        var grid = AppKeysFreeKeys.Grid(map, null, null, AppKeysModifiers.Control);
        Assert.Equal(AppKeysKeyUse.HandledByControl, Key(grid, "Z").Use);
        Assert.Equal(AppKeysKeyUse.HandledByControl, Key(grid, "C").Use);
        Assert.Equal(AppKeysKeyUse.Taken, Key(grid, "K").Use);
    }

    [Fact]
    public void AFreeKeyCopiesAsAKeyBinding()
    {
        Assert.Equal("<KeyBinding Gesture=\"Ctrl+Shift+K\" Command=\"{Binding YourCommand}\" />",
            AppKeysFreeKeys.KeyBindingXaml(new(44 + 10, AppKeysModifiers.Control | AppKeysModifiers.Shift)));
        Assert.Equal("<KeyBinding Gesture=\"Ctrl+7\" Command=\"{Binding YourCommand}\" />", AppKeysFreeKeys.KeyBindingXaml(new(34 + 7, AppKeysModifiers.Control)));
    }
}
