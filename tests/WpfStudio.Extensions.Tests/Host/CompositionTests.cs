using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The parts that extensions export and import.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class CompositionTests(UiThread ui)
{
    [Fact]
    public Task PartOfAnExtensionIsFoundWithWhatItImports() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var model = host.Service<SComponentModel, IComponentModel>();

        // The contract is a type of .NET, because the types of the sample can't be named here.
        var greeting = Assert.Single(model.GetExtensions<Func<string>>());

        Assert.Equal("found Microsoft.VisualStudio.Shell.Interop.IVsSolution", greeting());
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task SameItemIsAlwaysTheSameObject() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs", "B.cs");
        var items = host.Service<SComponentModel, IComponentModel>().GetService<IVsHierarchyItemManager>();
        var project = SolutionTests.ProjectsOf(host.Service<SVsSolution, IVsSolution>())[0];

        var root = items.GetHierarchyItem(project, VSConstants.VSITEMID_ROOT);
        var first = root.Children.First();
        var added = new List<string>();
        items.OnItemAdded += (_, change) => added.Add(change.Item.Text);
        host.Workspace.Show("B.cs", "C.cs");

        Assert.Equal(["B.cs", "C.cs"], root.Children.Select(item => item.Text));
        Assert.Same(root, root.Children.First().Parent);
        Assert.True(first.IsDisposed);
        Assert.Equal(["C.cs"], added);
        Assert.Equal(host.Workspace.PathOf("App", "B.cs"), root.Children.First().CanonicalName);
    });
}
