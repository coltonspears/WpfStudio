using WpfStudio.App.Features.AppKeys;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Workspace.AppKeys;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The keyboard map overlay over a small WPF project on disk, against a fake host: its choosers, chips, free keys, copying a
/// KeyBinding and going to a line. Reading the keys is the Workspace suite's subject; here it is what the overlay does with them.
/// </summary>
public sealed class AppKeysViewModelTests : IDisposable
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private readonly string _root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wpfstudio-appkeys-shell-" + Guid.NewGuid().ToString("N")));
    private readonly string _mainPath;
    private readonly string _ordersPath;
    private readonly FakeHost _host;

    public AppKeysViewModelTests()
    {
        Directory.CreateDirectory(_root);
        _mainPath = Path.Combine(_root, "MainWindow.xaml");
        _ordersPath = Path.Combine(_root, "OrdersView.xaml");
        File.WriteAllText(_mainPath, $$"""
            <Window x:Class="Shop.MainWindow" {{Ns}}>
              <Window.InputBindings>
                <KeyBinding Gesture="Ctrl+S" Command="{Binding OpenCommand}" />
              </Window.InputBindings>
              <DockPanel>
                <Menu>
                  <MenuItem Header="_File">
                    <MenuItem Header="_Save" Command="{Binding SaveCommand}" InputGestureText="Ctrl+S" />
                    <MenuItem Header="_Print" Command="{Binding PrintCommand}" InputGestureText="Ctrl+P" />
                  </MenuItem>
                </Menu>
              </DockPanel>
            </Window>
            """);
        File.WriteAllText(_ordersPath, $$"""
            <UserControl x:Class="Shop.OrdersView" {{Ns}}>
              <UserControl.InputBindings>
                <KeyBinding Gesture="Ctrl+D" Command="{Binding DeleteCommand}" />
              </UserControl.InputBindings>
            </UserControl>
            """);
        _host = new FakeHost(_root)
        {
            Loaded =
            [
                new("shop", "Shop", Path.Combine(_root, "Shop.csproj"), "net10.0-windows", null, true, [Listed(_mainPath), Listed(_ordersPath)]),
                new("core", "Core", Path.Combine(_root, "Core", "Core.csproj"), "net10.0", null, false, [Listed(Path.Combine(_root, "Core", "Order.cs"))]),
            ],
        };
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private static WorkspaceFile Listed(string path) => new(path, Path.GetFileName(path), "Page");

    private async Task<AppKeysViewModel> OpenAsync()
    {
        var keys = new AppKeysViewModel(_host);
        await keys.ShowAsync();
        return keys;
    }

    [Fact]
    public async Task TheChoosersListTheWpfProjectsAndTheWindowsWithKeys()
    {
        var opened = 0;
        var keys = new AppKeysViewModel(_host);
        keys.OpenChanged += () => opened++;

        await keys.ShowAsync();

        Assert.True(keys.IsOpen);
        Assert.False(keys.IsScanning);
        Assert.Equal([null, Path.Combine(_root, "Shop.csproj")], keys.Projects.Select(choice => choice.Key));
        // One WPF project is chosen at once; the project without XAML is not offered.
        Assert.Equal("Shop", keys.Project?.Display);
        Assert.Equal([null, _mainPath, _ordersPath], keys.Roots.Select(choice => choice.Key));
        Assert.Null(keys.Root?.Key);
        Assert.Contains(keys.Rows, row => row.Gesture == "Ctrl+D" && row.Binding.RootKey == _ordersPath);
        // Sorted by gesture.
        var gestures = keys.Rows.Where(row => row.Gesture.StartsWith("Ctrl+", StringComparison.Ordinal)).Select(row => row.Gesture).ToList();
        Assert.Equal(["Ctrl+D", "Ctrl+P", "Ctrl+S", "Ctrl+S"], gestures);

        keys.CloseCommand.Execute(null);
        Assert.False(keys.IsOpen);
        Assert.Equal(2, opened);
    }

    [Fact]
    public async Task ChoosingAWindowNarrowsTheTableTheProblemsAndTheFreeKeys()
    {
        var keys = await OpenAsync();

        keys.Root = keys.Roots.Single(choice => choice.Key == _mainPath);

        Assert.All(keys.Rows, row => Assert.Equal(_mainPath, row.Binding.RootKey));
        Assert.DoesNotContain(keys.Rows, row => row.Gesture == "Ctrl+D");
        Assert.Equal(_mainPath, keys.FreeScope?.Key);
        Assert.Contains(keys.Findings, finding => finding.Id == AppKeysRules.Contradicts);
        Assert.Contains(keys.Findings, finding => finding.Id == AppKeysRules.TextOnly);
        Assert.All(keys.Findings, finding => Assert.Equal(_mainPath, finding.Finding.Path));
        var menu = keys.Rows.Single(row => row.Binding.Kind == AppKeysKind.MenuText && row.Gesture == "Ctrl+S");
        Assert.True(menu.HasProblem);
        Assert.Contains(AppKeysRules.Contradicts, menu.Problem, StringComparison.Ordinal);

        // With Ctrl: S is bound, P only shown by a menu, and D is free here, since OrdersView's binding does not work in MainWindow.
        Assert.Equal(AppKeysKeyUse.Taken, Key(keys, "S").Use);
        Assert.Equal(AppKeysKeyUse.MenuTextOnly, Key(keys, "P").Use);
        Assert.Equal(AppKeysKeyUse.Free, Key(keys, "D").Use);
        Assert.Contains("in MainWindow", keys.FreeSummary, StringComparison.Ordinal);

        // Another scope for the free keys, without changing the table.
        keys.FreeScope = keys.FreeScopes.Single(choice => choice.Key is null);
        Assert.Equal(AppKeysKeyUse.Taken, Key(keys, "D").Use);
        Assert.All(keys.Rows, row => Assert.Equal(_mainPath, row.Binding.RootKey));

        // Other modifiers.
        keys.UseShift = true;
        Assert.All(keys.Keys, key => Assert.Equal(AppKeysModifiers.Control | AppKeysModifiers.Shift, key.Gesture.Modifiers));
        keys.UseControl = false;
        keys.UseShift = false;
        Assert.Equal(AppKeysKeyUse.NotAllowed, Key(keys, "S").Use);
        Assert.Contains("no modifier", keys.FreeSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EachChipAddsItsRowsAndNoneShowsEveryRow()
    {
        var keys = await OpenAsync();
        keys.Root = keys.Roots.Single(choice => choice.Key == _mainPath);
        var all = keys.Rows.Count;

        keys.ConflictsOnly = true;
        Assert.Equal(["Ctrl+S", "Ctrl+S"], keys.Rows.Select(row => row.Gesture));

        keys.ConflictsOnly = false;
        keys.ShowsTextOnly = true;
        Assert.Equal("Ctrl+P", Assert.Single(keys.Rows).Gesture);

        keys.ConflictsOnly = true;
        Assert.Equal(["Ctrl+P", "Ctrl+S", "Ctrl+S"], keys.Rows.Select(row => row.Gesture));
        Assert.StartsWith("3 of ", keys.Summary, StringComparison.Ordinal);

        keys.ConflictsOnly = false;
        keys.ShowsTextOnly = false;
        keys.AccessKeys = true;
        Assert.NotEmpty(keys.Rows);
        Assert.All(keys.Rows, row => Assert.Equal(AppKeysKind.AccessKey, row.Binding.Kind));

        keys.AccessKeys = false;
        keys.BuiltIn = true;
        Assert.Empty(keys.Rows);

        keys.BuiltIn = false;
        Assert.Equal(all, keys.Rows.Count);
    }

    [Fact]
    public async Task AFreeKeyIsCopiedAsAKeyBindingAndATakenOneIsNot()
    {
        var keys = await OpenAsync();
        keys.Root = keys.Roots.Single(choice => choice.Key == _mainPath);

        Assert.False(keys.CopyKeyBindingCommand.CanExecute(Key(keys, "S")));
        Assert.True(keys.CopyKeyBindingCommand.CanExecute(Key(keys, "K")));
        keys.CopyKeyBindingCommand.Execute(Key(keys, "K"));

        Assert.Equal("<KeyBinding Gesture=\"Ctrl+K\" Command=\"{Binding YourCommand}\" />", Assert.Single(_host.Copied));
        Assert.StartsWith("Copied <KeyBinding", keys.CopyStatus, StringComparison.Ordinal);

        _host.ClipboardBusy = true;
        keys.CopyKeyBindingCommand.Execute(Key(keys, "J"));
        Assert.Contains("clipboard", keys.CopyStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GoingToAKeyOrAProblemClosesTheOverlayAndOpensItsLine()
    {
        var keys = await OpenAsync();
        var delete = keys.Rows.Single(row => row.Gesture == "Ctrl+D");

        await keys.GoToCommand.ExecuteAsync(delete);

        Assert.False(keys.IsOpen);
        Assert.Equal((_ordersPath, 3), (_host.Navigations[^1].Path, _host.Navigations[^1].Line));
        Assert.True(_host.Navigations[^1].Column >= 1);

        await keys.ShowAsync();
        var contradicts = keys.Findings.First(finding => finding.Id == AppKeysRules.Contradicts);
        await keys.GoToFindingCommand.ExecuteAsync(contradicts);

        Assert.False(keys.IsOpen);
        Assert.Equal((_mainPath, contradicts.Finding.Line), (_host.Navigations[^1].Path, _host.Navigations[^1].Line));
        Assert.Equal(AppKeysTableRow.LocationOf(_mainPath, contradicts.Finding.Line), contradicts.Location);
    }

    [Fact]
    public async Task AnOpenDocumentIsReadAsTheEditorHasItAndTheChoicesStayAcrossReads()
    {
        var keys = await OpenAsync();
        keys.Root = keys.Roots.Single(choice => choice.Key == _ordersPath);
        keys.UseAlt = true;
        _host.Buffers[_ordersPath] = $$"""
            <UserControl x:Class="Shop.OrdersView" {{Ns}}>
              <UserControl.InputBindings><KeyBinding Gesture="Ctrl+E" Command="{Binding ExportCommand}" /></UserControl.InputBindings>
            </UserControl>
            """;

        await keys.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(_ordersPath, keys.Root?.Key);
        Assert.Equal(["Ctrl+E"], keys.Rows.Select(row => row.Gesture));
        Assert.True(keys.UseAlt);
        Assert.Equal(_ordersPath, keys.FreeScope?.Key);
    }

    [Fact]
    public async Task WithoutASolutionOrAWpfProjectTheOverlaySaysSo()
    {
        var closed = new FakeHost(null);
        var keys = new AppKeysViewModel(closed);
        await keys.ShowAsync();
        Assert.False(keys.IsOpen);
        Assert.Equal("Open a solution to see the keyboard map of its app", closed.Status);

        var noWpf = new FakeHost(_root) { Loaded = [new("core", "Core", Path.Combine(_root, "Core.csproj"), "net10.0", null, false, [Listed(Path.Combine(_root, "Order.cs"))])] };
        keys = new AppKeysViewModel(noWpf);
        await keys.ShowAsync();
        Assert.True(keys.IsOpen);
        Assert.Empty(keys.Rows);
        Assert.Empty(keys.Keys);
        Assert.Contains("No loaded project has XAML files", keys.Progress, StringComparison.Ordinal);
    }

    private static AppKeysKeyState Key(AppKeysViewModel keys, string label) => keys.Keys.Single(key => key.Label == label);

    private sealed class FakeHost(string? workspaceRoot) : IAppKeysHost
    {
        public IReadOnlyList<WorkspaceProject> Loaded { get; set; } = [];
        public Dictionary<string, string> Buffers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public FakeDialogs Dialogs { get; } = new();
        public string Status { get; private set; } = "";
        public List<(string Path, int Line, int Column)> Navigations { get; } = [];
        public List<string> Copied { get; } = [];
        public bool ClipboardBusy { get; set; }

        public string? WorkspacePath => workspaceRoot is null ? null : Path.Combine(workspaceRoot, "Shop.sln");
        public IReadOnlyList<string> WorkspaceFiles => [];
        public IReadOnlyList<string> OpenDocumentPaths => [.. Buffers.Keys];

        public event Action? DocumentsChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyDictionary<string, string> OpenDocumentTexts() => Buffers;
        public (string Path, int Line)? ActiveLocation => null;
        public string? SelectedExplorerFile => null;
        IUserDialogService IWorkbenchHost.Dialogs => Dialogs;
        public CancellationToken Lifetime => CancellationToken.None;
        public Task GuardAsync(Func<Task> action) => action();
        public void ReportStatus(string status) => Status = status;

        public Task NavigateAsync(string path, int line, int column)
        {
            Navigations.Add((path, line, column));
            return Task.CompletedTask;
        }

        public Task OpenDocumentAsync(string path) => Task.CompletedTask;
        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);

        public IUiDispatcher UiDispatcher { get; } = new InlineDispatcher();
        public IReadOnlyList<WorkspaceProject> LoadedProjects => Loaded;

        public bool CopyText(string text)
        {
            if (ClipboardBusy) return false;
            Copied.Add(text);
            return true;
        }
    }
}
