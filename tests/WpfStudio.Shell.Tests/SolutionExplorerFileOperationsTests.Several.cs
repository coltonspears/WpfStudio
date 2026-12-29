using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;

namespace WpfStudio.Shell.Tests;

/// <summary>Several files and folders selected at once, and what the commands do with them.</summary>
public sealed partial class SolutionExplorerFileOperationsTests
{
    private ExplorerNode NodeAt(SolutionExplorerViewModel explorer, params string[] parts) => Find(explorer.Nodes, At(["Shop", .. parts]))!;

    private static string[] Names(SolutionExplorerViewModel explorer) => [.. explorer.SelectedNodes.Select(node => node.Name)];

    [Fact]
    public void RowsAreAddedTakenOutAndSelectedFromOneToAnother()
    {
        var (explorer, _) = Open(true, SdkProject, "A.cs", "B.cs", "C.cs", "D.cs");
        var (a, b, c, d) = (NodeAt(explorer, "A.cs"), NodeAt(explorer, "B.cs"), NodeAt(explorer, "C.cs"), NodeAt(explorer, "D.cs"));
        explorer.SelectAlone(a);
        Assert.False(explorer.HasSeveral);

        explorer.Toggle(c);
        Assert.Equal(["A.cs", "C.cs"], Names(explorer));
        Assert.True(explorer.HasTwoFiles && a.IsMarked && c.IsMarked);
        Assert.Same(c, explorer.SelectedNode);

        explorer.Toggle(c);
        Assert.Equal(["A.cs"], Names(explorer));
        Assert.False(a.IsMarked || c.IsMarked);

        explorer.SelectAlone(b);
        explorer.ExtendTo(d);
        Assert.Equal(["B.cs", "C.cs", "D.cs"], Names(explorer));
        // The other way from the same row, and back by one.
        explorer.ExtendTo(a);
        Assert.Equal(["A.cs", "B.cs"], Names(explorer));
        Assert.Same(NodeAt(explorer, "B.cs"), explorer.ExtendBy(1)[^1]);
        Assert.Equal(["B.cs"], Names(explorer));

        // The menu of a selected row is for all of them; another row chosen in any way ends it.
        explorer.ExtendTo(d);
        explorer.SelectedNode = c;
        Assert.Equal(3, explorer.SelectedNodes.Count);
        explorer.SelectedNode = a;
        Assert.Equal(["A.cs"], Names(explorer));
        Assert.False(b.IsMarked || c.IsMarked || d.IsMarked);
    }

    [Fact]
    public void TheSelectionOutlivesATreeThatIsBuiltAnew()
    {
        var (explorer, _) = Open(true, SdkProject, "A.cs", "B.cs", "C.cs");
        explorer.SelectAlone(NodeAt(explorer, "A.cs"));
        explorer.Toggle(NodeAt(explorer, "C.cs"));
        explorer.Rebuild(keepState: true);
        Assert.Equal(["A.cs", "C.cs"], Names(explorer));
        Assert.True(NodeAt(explorer, "A.cs").IsMarked);
        Assert.Same(NodeAt(explorer, "C.cs"), explorer.SelectedNode);
    }

    [Fact]
    public async Task DeletingSeveralAsksOnceAndChangesTheProjectOnce()
    {
        var (explorer, host) = Open(false, "<Project ToolsVersion=\"15.0\">\n  <ItemGroup>\n    <Compile Include=\"A.cs\" />\n    <Compile Include=\"B.cs\" />\n    <Compile Include=\"C.cs\" />\n  </ItemGroup>\n</Project>\n", "A.cs", "B.cs", "C.cs");
        explorer.SelectAlone(NodeAt(explorer, "A.cs"));
        explorer.Toggle(NodeAt(explorer, "C.cs"));
        host.Dialogs.Confirmations.Enqueue(true);

        await explorer.DeleteCommand.ExecuteAsync(null);

        Assert.Empty(host.Dialogs.Confirmations);
        Assert.Equal([At("Shop", "A.cs"), At("Shop", "C.cs")], host.Recycled);
        var project = await File.ReadAllTextAsync(At("Shop", "Shop.csproj"));
        Assert.DoesNotContain("A.cs", project, StringComparison.Ordinal);
        Assert.Contains("B.cs", project, StringComparison.Ordinal);
        Assert.DoesNotContain("C.cs", project, StringComparison.Ordinal);
        Assert.False(explorer.HasSeveral);
    }

    [Fact]
    public async Task CutSeveralMovesThemTogetherAndTheirPathsAreCopiedLineByLine()
    {
        var (explorer, host) = Open(true, SdkProject, "A.cs", "B.cs", "Models/Order.cs");
        explorer.SelectAlone(NodeAt(explorer, "A.cs"));
        explorer.Toggle(NodeAt(explorer, "B.cs"));
        explorer.CopyRelativePathCommand.Execute(null);
        Assert.Equal(Path.Combine("Shop", "A.cs") + Environment.NewLine + Path.Combine("Shop", "B.cs"), host.Desktop.Copied[^1]);

        explorer.CutItemCommand.Execute(null);
        explorer.SelectAlone(NodeAt(explorer, "Models"));
        await explorer.PasteCommand.ExecuteAsync(null);

        Assert.True(File.Exists(At("Shop", "Models", "A.cs")) && File.Exists(At("Shop", "Models", "B.cs")));
        Assert.False(File.Exists(At("Shop", "A.cs")) || File.Exists(At("Shop", "B.cs")));
    }
}
