using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

public sealed class NearbySolutionsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-Nearby-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Add(string relative)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void FindsTheSolutionsOfTheWholeRepositoryNearestTheTopFirst()
    {
        var open = Add("src/app/App.sln");
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        var expected = new[] { Add("Everything.slnx"), Add("Fast.slnf"), Add("tools/Tools.sln"), open };
        Add("src/app/bin/Copied.sln");
        Add("node_modules/x/Native.sln");
        Add(".cache/Hidden.sln");
        Add("notes.slnotes");
        Assert.Equal(expected, NearbySolutions.Find(open));
    }

    [Fact]
    public void OutsideARepositoryOnlyTheWorkspacesOwnFolderIsSearched()
    {
        var open = Add("one/One.csproj");
        var beside = Add("one/One.sln");
        Add("two/Two.sln");
        // The temporary folder is in no repository, so the search starts at the project's folder.
        Assert.Equal([beside], NearbySolutions.Find(open));
    }

    [Fact]
    public void AWorktreesFileMarksTheTopOfTheRepositoryToo()
    {
        var open = Add("tree/src/App.sln");
        Add("tree/.git");
        var top = Add("tree/All.sln");
        Add("Outside.sln");
        Assert.Equal([top, open], NearbySolutions.Find(open));
    }

    [Fact]
    public void AFolderThatIsGoneFindsNothing()
    {
        Directory.CreateDirectory(_root);
        Assert.Empty(NearbySolutions.Find(Path.Combine(_root, "gone", "App.sln")));
    }
}
