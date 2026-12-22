using WpfStudio.Contracts;
using WpfStudio.Workspace.AppKeys;

namespace WpfStudio.Workspace.Tests;

/// <summary>Reading the loaded projects for the keyboard map, and finding a project and a window by the name someone writes.</summary>
public sealed class AppKeysSolutionTests : IDisposable
{
    private const string Ns = AppKeysScannerTests.Ns;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wpfstudio-appkeys-" + Guid.NewGuid().ToString("N"));

    public AppKeysSolutionTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
    }

    private static WorkspaceFile Listed(string path, bool generated = false) => new(path, Path.GetFileName(path), "Compile", generated);

    private static WorkspaceProject Project(string name, string projectPath, params WorkspaceFile[] files) =>
        new(name + projectPath.Length, name, projectPath, "net10.0-windows", null, true, files);

    [Fact]
    public void OnlyProjectsWithXamlAreReadOncePerProjectFileWithoutGeneratedFiles()
    {
        var sources = AppKeysSolution.Sources(
        [
            Project("Shop", "C:/Shop/Shop.csproj", Listed("C:/Shop/MainWindow.xaml"), Listed("C:/Shop/MainWindow.xaml.cs"), Listed("C:/Shop/obj/Debug/MainWindow.g.cs", generated: true),
                Listed("C:/Shop/obj/Debug/App.g.i.cs"), Listed("C:/Shop/readme.md")),
            // The same project loaded for a second framework adds its files once.
            Project("Shop", "C:/Shop/Shop.csproj", Listed("C:/Shop/MainWindow.xaml"), Listed("C:/Shop/Net48Only.cs")),
            Project("Core", "C:/Core/Core.csproj", Listed("C:/Core/Order.cs")),
            Project("Admin", "C:/Admin/Admin.csproj", Listed("C:/Admin/AdminWindow.xaml")),
        ]);

        Assert.Equal(["Admin", "Shop"], sources.Select(source => source.Name));
        Assert.Equal(["C:/Shop/MainWindow.xaml", "C:/Shop/MainWindow.xaml.cs", "C:/Shop/Net48Only.cs"], sources[1].Files);
        Assert.Equal("C:/Shop/Shop.csproj", sources[1].ProjectPath);
    }

    [Fact]
    public async Task AnOpenDocumentIsReadAsTheEditorHasItAndTheRestFromDisk()
    {
        var window = Path.Combine(_folder, "MainWindow.xaml");
        var palette = Path.Combine(_folder, "Palette.xaml");
        await System.IO.File.WriteAllTextAsync(window, $$"""<Window x:Class="Shop.MainWindow" {{Ns}}><Window.InputBindings><KeyBinding Gesture="Ctrl+S" Command="{Binding SaveCommand}" /></Window.InputBindings></Window>""");
        await System.IO.File.WriteAllTextAsync(palette, $$"""<UserControl x:Class="Shop.Palette" {{Ns}}><UserControl.InputBindings><KeyBinding Gesture="Ctrl+P" Command="{Binding PickCommand}" /></UserControl.InputBindings></UserControl>""");
        var open = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [window] = $$"""<Window x:Class="Shop.MainWindow" {{Ns}}><Window.InputBindings><KeyBinding Gesture="Ctrl+E" Command="{Binding ExportCommand}" /></Window.InputBindings></Window>""",
        };
        var missing = Path.Combine(_folder, "Gone.xaml");
        var sources = AppKeysSolution.Sources([Project("Shop", Path.Combine(_folder, "Shop.csproj"), Listed(window), Listed(palette), Listed(missing))]);

        var map = await AppKeysSolution.ScanAsync(sources, open, CancellationToken.None);

        Assert.Equal(["Ctrl+E", "Ctrl+P"], map.Bindings.Select(row => row.GestureText));
        Assert.Equal("1 file(s) could not be read.", Assert.Single(map.Notes));
    }

    [Fact]
    public async Task AProjectIsFoundByItsNameOrItsFile()
    {
        var map = await AppKeysScannerTests.MapAsync(new Dictionary<string, string>
        {
            ["C:/Shop/MainWindow.xaml"] = $$"""<Window x:Class="Shop.MainWindow" {{Ns}}><Window.InputBindings><KeyBinding Gesture="Ctrl+S" Command="{Binding SaveCommand}" /></Window.InputBindings></Window>""",
        });

        Assert.Equal("Shop", AppKeysSolution.FindProject(map, " shop ")?.Name);
        Assert.Equal("Shop", AppKeysSolution.FindProject(map, "Shop.csproj")?.Name);
        Assert.Equal("C:/Shop/Shop.csproj", AppKeysSolution.FindProject(map, "shop")?.Path);
        Assert.Null(AppKeysSolution.FindProject(map, "Admin"));
    }

    [Fact]
    public async Task AWindowIsFoundByItsNameFileOrPathAndACodeClassByItsFullName()
    {
        var map = await AppKeysScannerTests.MapAsync(new Dictionary<string, string>
        {
            ["C:/Shop/Views/MainWindow.xaml"] = $$"""<Window x:Class="Shop.MainWindow" {{Ns}}><Window.InputBindings><KeyBinding Gesture="Ctrl+S" Command="{Binding SaveCommand}" /></Window.InputBindings></Window>""",
            ["C:/Shop/Tools/Palette.cs"] = """
                using System.Windows;
                using System.Windows.Input;
                namespace Shop.Tools;
                public class Palette : Window
                {
                    public Palette() => InputBindings.Add(new KeyBinding(ApplicationCommands.Close, Key.W, ModifierKeys.Control));
                }
                """,
        });

        Assert.Equal("C:/Shop/Views/MainWindow.xaml", AppKeysSolution.FindRoot(map, null, "mainwindow")?.Key);
        Assert.Equal("C:/Shop/Views/MainWindow.xaml", AppKeysSolution.FindRoot(map, "C:/Shop/Shop.csproj", "MainWindow.xaml")?.Key);
        Assert.Equal("C:/Shop/Views/MainWindow.xaml", AppKeysSolution.FindRoot(map, null, @"Views\MainWindow.xaml")?.Key);
        Assert.Equal("C:/Shop/Views/MainWindow.xaml", AppKeysSolution.FindRoot(map, null, "C:/Shop/Views/MainWindow.xaml")?.Key);
        Assert.Equal("code:Shop.Tools.Palette", AppKeysSolution.FindRoot(map, null, "Shop.Tools.Palette")?.Key);
        Assert.Equal("code:Shop.Tools.Palette", AppKeysSolution.FindRoot(map, null, "Palette")?.Key);
        Assert.Null(AppKeysSolution.FindRoot(map, "C:/Admin/Admin.csproj", "MainWindow"));
        Assert.Null(AppKeysSolution.FindRoot(map, null, "Other.xaml"));
    }

    [Fact]
    public async Task FreeKeysOfAWholeProjectSayWhichProject()
    {
        var map = await AppKeysScannerTests.MapAsync(new Dictionary<string, string>
        {
            ["C:/Shop/MainWindow.xaml"] = $$"""<Window x:Class="Shop.MainWindow" {{Ns}}><Window.InputBindings><KeyBinding Gesture="Ctrl+S" Command="{Binding SaveCommand}" /></Window.InputBindings></Window>""",
        });

        Assert.Equal(AppKeysKeyUse.Taken, AppKeysFreeKeys.Grid(map, "C:/Shop/Shop.csproj", null, AppKeysModifiers.Control).Single(key => key.Label == "S").Use);
        Assert.Equal("Ctrl+K is free in Shop. Copy it to get a KeyBinding for it.",
            AppKeysFreeKeys.Grid(map, "C:/Shop/Shop.csproj", null, AppKeysModifiers.Control).Single(key => key.Label == "K").Tip);
        Assert.Equal("Ctrl+K is free in the solution's WPF projects. Copy it to get a KeyBinding for it.",
            AppKeysFreeKeys.Grid(map, null, null, AppKeysModifiers.Control).Single(key => key.Label == "K").Tip);
    }
}
