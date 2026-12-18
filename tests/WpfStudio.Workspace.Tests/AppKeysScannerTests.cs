using WpfStudio.Workspace.AppKeys;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// The keyboard map of a small WPF project written here: every XAML and C# form the scanner reads, the scopes, access keys with a
/// doubled underscore, built-in command gestures taken up through <c>Command="Save"</c>, and the bounds of a scan. Raw literals
/// have CRLF line endings in a Windows checkout, so every text is normalized first.
/// </summary>
public sealed class AppKeysScannerTests
{
    internal const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private const string Directory = "C:/Shop/";
    private const string WindowPath = Directory + "MainWindow.xaml";
    private const string CodeBehindPath = Directory + "MainWindow.xaml.cs";
    private const string CommandsPath = Directory + "AppCommands.cs";

    private static readonly string WindowText = $$"""
        <Window x:Class="Shop.MainWindow" {{Ns}} xmlns:local="clr-namespace:Shop">
          <Window.InputBindings>
            <KeyBinding Key="S" Modifiers="Ctrl" Command="{Binding SaveCommand}" />
            <KeyBinding Gesture="Ctrl+O" Command="ApplicationCommands.Open" />
            <KeyBinding Command="{x:Static local:AppCommands.Export}">
              <KeyBinding.Gesture>Ctrl+Shift+E</KeyBinding.Gesture>
            </KeyBinding>
            <KeyBinding Gesture="F5">
              <KeyBinding.Command><Binding Path="RefreshCommand" /></KeyBinding.Command>
            </KeyBinding>
            <MouseBinding MouseAction="LeftDoubleClick" Command="{Binding OpenCommand}" />
            <MouseBinding Gesture="Ctrl+WheelClick" Command="{Binding ResetZoomCommand}" />
          </Window.InputBindings>
          <Window.CommandBindings>
            <CommandBinding Command="Save" Executed="OnSave" />
            <CommandBinding Command="ApplicationCommands.Copy" Executed="OnCopy" />
          </Window.CommandBindings>
          <DockPanel>
            <Menu DockPanel.Dock="Top">
              <MenuItem Header="_File">
                <MenuItem Header="_Save" Command="Save" InputGestureText="Ctrl+S" />
                <MenuItem Header="Save__As" InputGestureText="Ctrl+Shift+S" Click="OnSaveAs" />
              </MenuItem>
            </Menu>
            <ListBox x:Name="Orders">
              <ListBox.InputBindings>
                <KeyBinding Key="Delete" Command="{Binding DeleteOrderCommand}" />
              </ListBox.InputBindings>
            </ListBox>
            <StackPanel>
              <Label Content="_Name" Target="{Binding ElementName=NameBox}" />
              <TextBox x:Name="NameBox" />
              <Button Content="_Ok" Command="{Binding OkCommand}" />
              <CheckBox><AccessText>_Remember me</AccessText></CheckBox>
              <TabControl><TabItem Header="_General" /></TabControl>
              <GroupBox Header="Op_tions" />
              <Expander Header="_Details" />
              <RadioButton Content="_Large" />
              <Button><StackPanel><Image /><AccessText Text="_Help" /></StackPanel></Button>
            </StackPanel>
          </DockPanel>
        </Window>
        """;

    private const string CodeBehindText = """
        using System.Windows;
        using System.Windows.Controls;
        using System.Windows.Input;

        namespace Shop;

        public partial class MainWindow : Window
        {
            public MainWindow(Key key, ModifierKeys modifiers)
            {
                InitializeComponent();
                InputBindings.Add(new KeyBinding(ApplicationCommands.Close, Key.W, ModifierKeys.Control));
                InputBindings.Add(new KeyBinding { Key = Key.Q, Command = ViewModel.QuitCommand });
                searchBox.InputBindings.Add(new KeyBinding(FocusCommand, new KeyGesture(Key.K, ModifierKeys.Control | ModifierKeys.Alt)));
                this.InputBindings.Add(new MouseBinding(ZoomCommand, new MouseGesture(MouseAction.WheelClick, ModifierKeys.Shift)));
                InputBindings.Add(new KeyBinding(PrintCommand, key, modifiers));
                CommandBindings.Add(new CommandBinding(AppCommands.Export, OnExport));
                CommandManager.RegisterClassInputBinding(typeof(TextBox), new KeyBinding(AppCommands.Find, new KeyGesture(Key.F3, ModifierKeys.Shift)));
                var refused = new KeyGesture(Key.A);
            }
        }
        """;

    private const string CommandsText = """
        using System.Windows.Input;

        namespace Shop;

        public static class AppCommands
        {
            public static readonly RoutedUICommand Export = new("Export", "Export", typeof(AppCommands),
                new InputGestureCollection { new KeyGesture(Key.E, ModifierKeys.Control) });
            public static RoutedCommand Print { get; } = new RoutedCommand("Print", typeof(AppCommands),
                new InputGestureCollection(new InputGesture[] { new KeyGesture(Key.P, ModifierKeys.Control | ModifierKeys.Shift) }));
            public static readonly RoutedUICommand Find = new RoutedUICommand("Find", "Find", typeof(AppCommands));

            static AppCommands() => Find.InputGestures.Add(new KeyGesture(Key.F3));
        }
        """;

    internal static Task<AppKeysMap> MapAsync(IReadOnlyDictionary<string, string> files, int mostFiles = AppKeysScanner.DefaultMostFiles) =>
        AppKeysScanner.ScanAsync([new("Shop", Directory + "Shop.csproj", [.. files.Keys])],
            (path, _) => Task.FromResult(files.TryGetValue(path, out var text) ? text.ReplaceLineEndings("\n") : null), CancellationToken.None, mostFiles);

    private static Task<AppKeysMap> ShopAsync() =>
        MapAsync(new Dictionary<string, string> { [WindowPath] = WindowText, [CodeBehindPath] = CodeBehindText, [CommandsPath] = CommandsText });

    private static AppKeysBinding Row(AppKeysMap map, AppKeysKind kind, string gesture) => map.Bindings.Single(row => row.Kind == kind && row.GestureText == gesture);

    [Fact]
    public async Task EveryXamlBindingFormIsReadWithItsCommandAndScope()
    {
        var map = await ShopAsync();

        var save = Row(map, AppKeysKind.KeyBinding, "Ctrl+S");
        Assert.Equal(("SaveCommand", "Binding:SaveCommand"), (save.Command, save.CommandId));
        Assert.Equal((WindowPath, 3, 6), (save.Path, save.Line, save.Column));
        Assert.Equal(("MainWindow", WindowPath, "MainWindow"), (save.Scope, save.RootKey, save.Root));
        Assert.Equal("Window/Window.InputBindings/KeyBinding[1]", save.ElementPath);
        Assert.Equal(Directory + "Shop.csproj", save.Project);
        Assert.Equal("ApplicationCommands.Open", Row(map, AppKeysKind.KeyBinding, "Ctrl+O").Command);
        Assert.Equal("AppCommands.Export", Row(map, AppKeysKind.KeyBinding, "Ctrl+Shift+E").Command);
        Assert.Equal("RefreshCommand", Row(map, AppKeysKind.KeyBinding, "F5").Command);
        Assert.Equal("OpenCommand", Row(map, AppKeysKind.MouseBinding, "LeftDoubleClick").Command);
        Assert.Equal("ResetZoomCommand", Row(map, AppKeysKind.MouseBinding, "Ctrl+WheelClick").Command);

        var delete = Row(map, AppKeysKind.KeyBinding, "Delete");
        Assert.Equal("MainWindow › ListBox Orders", delete.Scope);
        Assert.Equal("Window/DockPanel/ListBox#Orders/ListBox.InputBindings/KeyBinding", delete.ElementPath);

        Assert.Equal(["Ctrl+S", "Ctrl+Shift+S"], map.Bindings.Where(row => row.Kind == AppKeysKind.MenuText).Select(row => row.GestureText).Order());
        Assert.Equal("\"Save\" · ApplicationCommands.Save", Row(map, AppKeysKind.MenuText, "Ctrl+S").Command);
        Assert.Equal("\"Save_As\" · Click: OnSaveAs", Row(map, AppKeysKind.MenuText, "Ctrl+Shift+S").Command);
        Assert.Equal("MainWindow › menu \"File\"", Row(map, AppKeysKind.MenuText, "Ctrl+S").Scope);
    }

    [Fact]
    public async Task AccessKeysAreReadFromEveryHolderAndADoubledUnderscoreIsText()
    {
        var map = await ShopAsync();
        var keys = map.Bindings.Where(row => row.Kind == AppKeysKind.AccessKey).ToDictionary(row => row.GestureText, row => row.Command);

        Assert.Equal(["Alt+D", "Alt+F", "Alt+G", "Alt+H", "Alt+L", "Alt+N", "Alt+O", "Alt+R", "Alt+S", "Alt+T"], keys.Keys.Order());
        Assert.Equal("menu item \"File\"", keys["Alt+F"]);
        Assert.Equal("menu item \"Save\" · ApplicationCommands.Save", keys["Alt+S"]);
        Assert.Equal("label \"Name\" · focuses NameBox", keys["Alt+N"]);
        Assert.Equal("button \"Ok\" · OkCommand", keys["Alt+O"]);
        Assert.Equal("check box \"Remember me\"", keys["Alt+R"]);
        Assert.Equal("access text \"Help\" in button", keys["Alt+H"]);
        Assert.Equal("group box \"Options\"", keys["Alt+T"]);
        Assert.Equal("MainWindow › menu \"File\"", Row(map, AppKeysKind.AccessKey, "Alt+S").Scope);
        Assert.Equal("MainWindow › main menu", Row(map, AppKeysKind.AccessKey, "Alt+F").Scope);
        Assert.Equal("MainWindow", Row(map, AppKeysKind.AccessKey, "Alt+O").Scope);
    }

    [Fact]
    public async Task CodeBindingsJoinTheWindowTheirClassIsTheCodeOf()
    {
        var map = await ShopAsync();

        var close = Row(map, AppKeysKind.KeyBinding, "Ctrl+W");
        Assert.Equal(("ApplicationCommands.Close", WindowPath, "MainWindow (code)"), (close.Command, close.RootKey, close.Scope));
        Assert.Equal((CodeBehindPath, 12, 27), (close.Path, close.Line, close.Column));
        Assert.Equal("MainWindow.MainWindow", close.ElementPath);
        Assert.Equal("ViewModel.QuitCommand", Row(map, AppKeysKind.KeyBinding, "Q").Command);
        Assert.Equal("MainWindow › searchBox (code)", Row(map, AppKeysKind.KeyBinding, "Ctrl+Alt+K").Scope);
        Assert.Equal("ZoomCommand", Row(map, AppKeysKind.MouseBinding, "Shift+WheelClick").Command);
        Assert.Equal("PrintCommand", Row(map, AppKeysKind.KeyBinding, "set in code").Command);

        var find = Row(map, AppKeysKind.KeyBinding, "Shift+F3");
        Assert.Equal(("class:TextBox", "every TextBox", "every TextBox (class binding)"), (find.RootKey, find.Root, find.Scope));
    }

    [Fact]
    public async Task CommandGesturesComeFromCodeAndTheBuiltInTable()
    {
        var map = await ShopAsync();

        // Command="Save" and Command="ApplicationCommands.Copy" in CommandBindings take up WPF's own gestures.
        var save = Row(map, AppKeysKind.BuiltIn, "Ctrl+S");
        Assert.Equal(("ApplicationCommands.Save", WindowPath, 15), (save.Command, save.Path, save.Line));
        Assert.Equal(["Ctrl+C", "Ctrl+Insert"], map.Bindings.Where(row => row.Kind == AppKeysKind.BuiltIn && row.Command == "ApplicationCommands.Copy").Select(row => row.GestureText));

        // AppCommands.Export is bound in the window's code: its gesture works there.
        var export = Row(map, AppKeysKind.CommandGesture, "Ctrl+E");
        Assert.Equal(("AppCommands.Export", CodeBehindPath, WindowPath), (export.Command, export.Path, export.RootKey));
        // Print and Find are bound nowhere: they are listed where their gestures are written.
        var print = Row(map, AppKeysKind.CommandGesture, "Ctrl+Shift+P");
        Assert.Equal(("AppCommands.Print", CommandsPath, "where a CommandBinding for it is (none in this project)"), (print.Command, print.Path, print.Scope));
        Assert.Equal("AppCommands.Find", Row(map, AppKeysKind.CommandGesture, "F3").Command);
        Assert.Equal("set in code", Row(map, AppKeysKind.CommandGesture, "A").Command);
    }

    [Fact]
    public async Task AGestureTheCodeAddsToABuiltInCommandIsKeptBesideItsOwn()
    {
        var map = await MapAsync(new Dictionary<string, string>
        {
            [WindowPath] = $$"""
                <Window x:Class="Shop.MainWindow" {{Ns}}>
                  <Window.CommandBindings><CommandBinding Command="Save" Executed="OnSave" /></Window.CommandBindings>
                  <Menu><MenuItem Header="_File"><MenuItem Header="_Save" Command="Save" InputGestureText="Ctrl+Shift+S" /></MenuItem></Menu>
                </Window>
                """,
            [CodeBehindPath] = """
                using System.Windows.Input;
                namespace Shop;
                public partial class MainWindow
                {
                    public MainWindow() => ApplicationCommands.Save.InputGestures.Add(new KeyGesture(Key.S, ModifierKeys.Control | ModifierKeys.Shift));
                }
                """,
        });

        var save = map.Bindings.Where(row => row.CommandId == "ApplicationCommands.Save" && row.RootKey == WindowPath).ToList();
        Assert.Contains(save, row => row.Kind == AppKeysKind.BuiltIn && row.Gesture?.Display == "Ctrl+S");
        Assert.Contains(save, row => row.Kind == AppKeysKind.CommandGesture && row.Gesture?.Display == "Ctrl+Shift+S");
        // The menu shows the gesture the code gave Save, so it does not contradict it, and the key is not free.
        Assert.DoesNotContain(map.Findings, finding => finding.Id == AppKeysRules.Contradicts);
        var grid = AppKeysFreeKeys.Grid(map, null, WindowPath, AppKeysModifiers.Control | AppKeysModifiers.Shift);
        Assert.Equal(AppKeysKeyUse.Taken, grid.Single(key => key.Label == "S").Use);
    }

    [Fact]
    public async Task TheRootsAreTheWindowsAndClassesWithKeys()
    {
        var map = await ShopAsync();

        Assert.Equal(["AppCommands", "every TextBox", "MainWindow"], map.Roots.Select(root => root.Name));
        var window = map.Roots.Single(root => root.Key == WindowPath);
        Assert.Equal("Window", window.Kind);
        Assert.Contains(new AppKeysControl("TextBox"), window.Controls);
        Assert.Contains(new AppKeysControl("ListBox"), window.Controls);
        Assert.Contains("class:TextBox", window.Related);
        Assert.Equal([new AppKeysProject("Shop", Directory + "Shop.csproj")], map.Projects);
        Assert.False(map.Truncated);
        Assert.Equal(map.Bindings.Select(row => row.GestureText).Order(Comparer<string>.Create(AppKeysGestureText.CompareNatural)), map.Bindings.Select(row => row.GestureText));
    }

    [Fact]
    public async Task ViewsAWindowShowsShareItsControls()
    {
        var map = await MapAsync(new Dictionary<string, string>
        {
            [Directory + "MainWindow.xaml"] = $"""<Window x:Class="Shop.MainWindow" {Ns} xmlns:views="clr-namespace:Shop.Views"><Window.InputBindings><KeyBinding Gesture="Ctrl+Z" Command="{"{"}Binding UndoCommand{"}"}" /></Window.InputBindings><views:EditorView /></Window>""",
            [Directory + "EditorView.xaml"] = $"""<UserControl x:Class="Shop.Views.EditorView" {Ns}><Grid><TextBox /></Grid><UserControl.InputBindings><KeyBinding Gesture="F9" /></UserControl.InputBindings></UserControl>""",
        });

        var window = map.Roots.Single(root => root.Name == "MainWindow");
        Assert.Contains(Directory + "EditorView.xaml", window.Related);
        Assert.Contains(new AppKeysControl("TextBox"), window.Controls);
        Assert.Contains(Directory + "MainWindow.xaml", map.Roots.Single(root => root.Name == "EditorView").Related);
        Assert.Contains(map.Findings, finding => finding.Id == AppKeysRules.Shadowed && finding.GestureText == "Ctrl+Z");
    }

    [Fact]
    public async Task AScanStopsAtItsFileBudgetAndSaysSo()
    {
        var files = new Dictionary<string, string>
        {
            [Directory + "A.xaml"] = $"""<Window {Ns}><Window.InputBindings><KeyBinding Gesture="F2" /></Window.InputBindings></Window>""",
            [Directory + "B.xaml"] = $"""<Window {Ns}><Window.InputBindings><KeyBinding Gesture="F3" /></Window.InputBindings></Window>""",
            [Directory + "obj/Debug/B.g.cs"] = "class KeyBinding { }",
        };

        var map = await MapAsync(files, mostFiles: 1);

        Assert.True(map.Truncated);
        Assert.Equal(["F2"], map.Bindings.Select(row => row.GestureText));
        Assert.Contains(map.Notes, note => note.Contains("read 1 of 2 files", StringComparison.Ordinal));
        Assert.False(AppKeysScanner.IsSourceFile(Directory + "obj/Debug/B.g.cs"));
        Assert.False(AppKeysScanner.IsSourceFile(Directory + "Properties/Resources.Designer.cs"));
        Assert.True(AppKeysScanner.IsSourceFile(Directory + "Views/Main View.xaml"));
    }
}
