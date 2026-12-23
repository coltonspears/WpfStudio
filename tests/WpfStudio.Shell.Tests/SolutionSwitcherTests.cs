using System.Collections.ObjectModel;
using WpfStudio.App.Features.Workbench;

namespace WpfStudio.Shell.Tests;

public sealed class SolutionSwitcherTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-Switcher-" + Guid.NewGuid().ToString("N"));
    private readonly Host _host = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Add(string relative, string branch = "main")
    {
        var path = Path.Combine(_root, relative);
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        File.WriteAllText(Path.Combine(folder, ".git", "HEAD"), "ref: refs/heads/" + branch + "\n");
        File.WriteAllText(path, "");
        return path;
    }

    private SolutionSwitcherViewModel Open(params string[] recent)
    {
        foreach (var path in recent) _host.RecentWorkspaces.Add(path);
        _host.WorkspacePath = recent.FirstOrDefault();
        var switcher = new SolutionSwitcherViewModel(_host);
        switcher.ShowCommand.Execute(null);
        return switcher;
    }

    [Fact]
    public async Task OpensOnThePreviousSolutionSoEnterGoesBackToIt()
    {
        var (shop, tools) = (Add(@"shop\Shop.sln"), Add(@"tools\Tools.sln", "feature/x"));
        var switcher = Open(shop, tools);
        Assert.Equal(["Shop", "Tools"], switcher.Solutions.Select(row => row.Name));
        Assert.True(switcher.Solutions[0].IsCurrent);
        Assert.Same(switcher.Solutions[1], switcher.Selected);
        await UntilAsync(() => switcher.Solutions[1].Branch == "feature/x");
        Assert.Equal("main", switcher.Solutions[0].Branch);

        await switcher.OpenCommand.ExecuteAsync(null);
        Assert.Equal([tools], _host.Opened);
        Assert.False(switcher.IsOpen);
    }

    [Fact]
    public async Task ListsTheRepositorysOtherSolutionsAndFindsByFolderAndBranch()
    {
        var shop = Add(@"shop\Shop.sln", "release/9");
        File.WriteAllText(Path.Combine(_root, "shop", "Shop.Fast.slnf"), "");
        var switcher = Open(shop, Add(@"tools\Tools.sln"));
        await UntilAsync(() => switcher.Solutions.Count == 3 && switcher.Solutions.All(row => row.Branch is not null));
        Assert.Equal("Shop.Fast", switcher.Solutions[2].Name);
        Assert.Equal("IN THIS REPOSITORY", switcher.Solutions[2].Group);
        Assert.False(switcher.Solutions[2].CanForget);

        switcher.Filter = "release fast";
        Assert.Equal("Shop.Fast", Assert.Single(switcher.Solutions).Name);
        Assert.Same(switcher.Solutions[0], switcher.Selected);
        switcher.Filter = "nothing like it";
        Assert.Empty(switcher.Solutions);
        Assert.Contains("No solution", switcher.EmptyText);
        Assert.False(switcher.OpenCommand.CanExecute(null));
    }

    [Fact]
    public async Task ABranchTypedBeforeTheBranchesAreReadIsStillFound()
    {
        var switcher = Open(Add(@"shop\Shop.sln"), Add(@"tools\Tools.sln", "feature/x"));
        switcher.Filter = "feature/x";
        await UntilAsync(() => switcher.Solutions.Count == 1);
        Assert.Equal("Tools", switcher.Solutions[0].Name);
        Assert.Same(switcher.Solutions[0], switcher.Selected);
    }

    [Fact]
    public async Task ASolutionThatIsGoneIsTakenOffTheListRatherThanOpened()
    {
        var (shop, gone) = (Add(@"shop\Shop.sln"), Path.Combine(_root, "gone", "Gone.sln"));
        var switcher = Open(shop, gone);
        await switcher.OpenCommand.ExecuteAsync(null);
        Assert.Empty(_host.Opened);
        Assert.Equal([shop], _host.RecentWorkspaces);
        Assert.Contains("no longer there", _host.Status);
        Assert.Equal(1, _host.Saves);
    }

    [Fact]
    public async Task AnotherWindowAndForgettingLeaveThisSolutionOpen()
    {
        var (shop, tools) = (Add(@"shop\Shop.sln"), Add(@"tools\Tools.sln"));
        var switcher = Open(shop, tools);
        await switcher.OpenInNewWindowCommand.ExecuteAsync(null);
        Assert.Equal([tools], _host.OpenedInNewWindow);
        Assert.Empty(_host.Opened);

        switcher.ShowCommand.Execute(null);
        switcher.ForgetCommand.Execute(switcher.Solutions[0]);
        Assert.Equal(2, switcher.Solutions.Count);
        switcher.ForgetCommand.Execute(switcher.Solutions[1]);
        Assert.Equal([shop], _host.RecentWorkspaces);
        await switcher.OpenCommand.ExecuteAsync(switcher.Solutions[0]);
        Assert.Empty(_host.Opened);
    }

    [Fact]
    public void WithNothingOpenedYetItSaysWhatTheListIsFor()
    {
        Directory.CreateDirectory(_root);
        var switcher = Open();
        Assert.Empty(switcher.Solutions);
        Assert.Contains("listed here", switcher.EmptyText);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The expected state was not reached.");
            await Task.Delay(20);
        }
    }

    private sealed class Host : ISolutionSwitcherHost
    {
        public ObservableCollection<string> RecentWorkspaces { get; } = [];
        public string? WorkspacePath { get; set; }
        public CancellationToken Lifetime => CancellationToken.None;
        public List<string> Opened { get; } = [];
        public List<string> OpenedInNewWindow { get; } = [];
        public string Status { get; private set; } = "";
        public int Saves { get; private set; }

        public Task OpenWorkspaceHereAsync(string path)
        {
            Opened.Add(path);
            return Task.CompletedTask;
        }

        public void OpenWorkspaceInNewWindow(string path) => OpenedInNewWindow.Add(path);
        public void RecentWorkspacesEdited() => Saves++;
        public void ReportStatus(string status) => Status = status;
        public void ReportBackgroundFault(Exception fault) => Assert.Fail(fault.ToString());
    }
}
