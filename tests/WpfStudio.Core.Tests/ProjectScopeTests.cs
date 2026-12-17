using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

/// <summary>A project's tree may show files linked from outside its folder; only what lies inside the folder may be changed on disk from it.</summary>
public sealed class ProjectScopeTests
{
    private static readonly string Solution = Path.Combine(Path.GetTempPath(), "WpfStudio-Scope", "Shop");
    private static string At(params string[] parts) => Path.Combine([Solution, .. parts]);
    private static readonly string Project = At("Shop.App", "Shop.App.csproj");

    [Fact]
    public void OnlyWhatLiesInsideTheProjectsFolderIsItsOwn()
    {
        Assert.True(ProjectScope.Contains(Project, At("Shop.App", "Models", "Order.cs")));
        Assert.True(ProjectScope.Contains(Project, At("Shop.App", "Models")));
        // A linked file, the folders the tree shows on the way to it, and the project's folder itself are not.
        Assert.False(ProjectScope.Contains(Project, At("Shared", "Version.cs")));
        Assert.False(ProjectScope.Contains(Project, At("Shop.App", "..", "Shared", "Version.cs")));
        Assert.False(ProjectScope.Contains(Project, At("Shop.App", "..")));
        Assert.False(ProjectScope.Contains(Project, At("Shop.App", "..", "Shared")));
        Assert.False(ProjectScope.Contains(Project, At("Shop.App")));
        Assert.False(ProjectScope.Contains(Project, At("Shop.AppOther", "A.cs")));
    }

    [Fact]
    public void ItemsGoOnlyIntoTheProjectsFolderOrAFolderInsideIt()
    {
        Assert.True(ProjectScope.HoldsFolder(Project, At("Shop.App")));
        Assert.True(ProjectScope.HoldsFolder(Project, At("Shop.App", "Views")));
        Assert.False(ProjectScope.HoldsFolder(Project, At("Shop.App", "..")));
        Assert.False(ProjectScope.HoldsFolder(Project, At("Shared")));
        Assert.Null(ProjectScope.FolderProblem(Project, At("Shop.App", "Views")));
        Assert.Contains("outside the folder of Shop.App", ProjectScope.FolderProblem(Project, At("Shared")));
    }

    [Fact]
    public void ALinkedItemCanOnlyBeRemovedFromTheProject()
    {
        Assert.Null(ProjectScope.ItemProblem(Project, At("Shop.App", "Order.cs"), "deleted"));
        Assert.Equal("Version.cs is outside the folder of Shop.App: it is linked into the project, and other projects may use it. It can only be removed from the project, not deleted.",
            ProjectScope.ItemProblem(Project, At("Shared", "Version.cs"), "deleted"));
        Assert.NotNull(ProjectScope.ItemProblem(Project, At("Shop.App", ".."), "moved"));
    }
}
