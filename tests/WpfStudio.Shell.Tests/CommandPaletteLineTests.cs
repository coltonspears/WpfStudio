using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.Shell.Tests;

/// <summary>The palette's ':' mode and a line after a file name, against a fake host.</summary>
public sealed class CommandPaletteLineTests
{
    [Fact]
    public async Task ATypedLineIsShownBehindThePaletteAndGoneToOnEnter()
    {
        var host = new Host { Lines = (40, 482) };
        var palette = new CommandPaletteViewModel(host);

        palette.OpenLine();
        Assert.Equal(PaletteMode.Line, palette.Mode);
        Assert.Equal("Go to line", palette.ModeLabel);
        // Nothing typed yet: the range is on show, and Enter has nothing to do.
        Assert.Contains("Lines 1 – 482", Assert.Single(palette.Results).Detail);
        Assert.Null(palette.Selected);
        Assert.Empty(host.Previews);

        palette.Query = ":120";
        Assert.Equal("Go to line 120", palette.Selected?.Label);
        palette.Query = ":120:8";
        Assert.Equal("Go to line 120, column 8", palette.Selected?.Label);
        palette.Query = ":+5";
        Assert.Equal("Go to line 45", palette.Selected?.Label);
        Assert.Equal([new LineTarget(120), new LineTarget(120, 8), new LineTarget(45)], host.Previews);

        await palette.ExecuteCommand.ExecuteAsync(null);
        Assert.False(palette.IsOpen);
        Assert.Equal([new LineTarget(45)], host.Gone);
        // The caret is not put back first: going there reads where it was.
        Assert.Equal([true], host.PreviewEnds);
    }

    [Fact]
    public void ClosingOrLeavingTheModePutsTheCaretBack()
    {
        var host = new Host { Lines = (40, 482) };
        var palette = new CommandPaletteViewModel(host);

        palette.OpenLine();
        palette.Query = ":9000";
        Assert.Equal("Go to line 482", palette.Selected?.Label);
        Assert.Contains("last line", palette.Selected?.Detail);
        Assert.Equal([new LineTarget(482, 1, Clamped: true)], host.Previews);
        palette.CloseCommand.Execute(null);
        Assert.Equal([false], host.PreviewEnds);
        Assert.Empty(host.Gone);

        // Text that is no line ends the preview as well, and so does another mode.
        palette.OpenLine();
        palette.Query = ":12";
        palette.Query = ":12x";
        Assert.Null(palette.Selected);
        Assert.Equal([false, false], host.PreviewEnds);
        palette.Query = ":12";
        palette.Query = ">";
        Assert.True(palette.IsCommandMode);
        Assert.Equal([false, false, false], host.PreviewEnds);
        palette.CloseCommand.Execute(null);
        Assert.Equal(3, host.PreviewEnds.Count);
    }

    [Fact]
    public void WithoutAFileTheModeSaysSo()
    {
        var host = new Host();
        var palette = new CommandPaletteViewModel(host);
        palette.OpenLine();
        palette.Query = ":12";
        Assert.Equal("Open a file to go to a line in it", Assert.Single(palette.Results).Label);
        Assert.Null(palette.Selected);
        Assert.Empty(host.Previews);
    }

    [Fact]
    public async Task AFileNameMayEndInALine()
    {
        var host = new Host { Files = [@"C:\Shop\Order.cs", @"C:\Shop\Views\OrderView.xaml", @"C:\Shop\Program.cs"] };
        var palette = new CommandPaletteViewModel(host);
        palette.OpenFiles();

        // The colon alone still lists the file, as it did before the colon.
        palette.Query = "order.cs:";
        Assert.Equal(PaletteMode.Files, palette.Mode);
        Assert.Equal("Order.cs", palette.Results[0].Label);
        Assert.DoesNotContain("line", palette.Results[0].Detail);

        palette.Query = "order.cs:120";
        Assert.Equal("Order.cs", palette.Selected?.Label);
        Assert.EndsWith("line 120", palette.Selected?.Detail);
        palette.Query = "order.cs:120:8";
        Assert.EndsWith("line 120, column 8", palette.Selected?.Detail);
        await palette.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal([(@"C:\Shop\Order.cs", 120, 8)], host.Navigations);
        Assert.Empty(host.Previews);
    }

    private sealed class Host : ICommandPaletteHost
    {
        public (int Line, int Count)? Lines { get; set; }
        public List<LineTarget> Previews { get; } = [];
        public List<bool> PreviewEnds { get; } = [];
        public List<LineTarget> Gone { get; } = [];
        public (int Line, int Count)? ActiveLines => Lines;
        public void PreviewLine(LineTarget target) => Previews.Add(target);
        public void EndLinePreview(bool accepted) => PreviewEnds.Add(accepted);

        public Task GoToLineAsync(LineTarget target)
        {
            Gone.Add(target);
            return Task.CompletedTask;
        }

        public void PaletteOpenChanged() { }
        public List<string> Files { get; set; } = [];
        public List<(string Path, int Line, int Column)> Navigations { get; } = [];

        public event Action? DocumentsChanged
        {
            add { }
            remove { }
        }

        public IEnumerable<PaletteEntry> CommandEntries() => [];
        public PaletteEntry FileEntry(string path) => new(Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", () => Task.CompletedTask, IconKind: "File");
        public string WorkspaceRoot => @"C:\Shop";
        public bool IsSymbolSearchAvailable => false;
        public Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolsAsync(string query, CancellationToken token) => Task.FromResult<IReadOnlyList<SymbolSearchResult>>([]);
        public IReadOnlyList<string> RecentFiles => [];
        public Task<DocumentOutline?> GetOutlineAsync(CancellationToken token) => Task.FromResult<DocumentOutline?>(null);
        public string? WorkspacePath => @"C:\Shop\Shop.sln";
        public IReadOnlyList<string> WorkspaceFiles => Files;
        public IReadOnlyList<string> OpenDocumentPaths => [];
        public IReadOnlyDictionary<string, string> OpenDocumentTexts() => new Dictionary<string, string>();
        public (string Path, int Line)? ActiveLocation => null;
        public string? SelectedExplorerFile => null;
        public IUserDialogService Dialogs => new FakeDialogs();
        public CancellationToken Lifetime => CancellationToken.None;
        public Task GuardAsync(Func<Task> action) => action();
        public void ReportStatus(string status) { }

        public Task NavigateAsync(string path, int line, int column)
        {
            Navigations.Add((path, line, column));
            return Task.CompletedTask;
        }

        public Task OpenDocumentAsync(string path) => Task.CompletedTask;
        public Task<bool> CloseDocumentAsync(string path) => Task.FromResult(true);
    }
}
