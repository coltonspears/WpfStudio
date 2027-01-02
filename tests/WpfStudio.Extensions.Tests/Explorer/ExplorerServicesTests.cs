using Microsoft.Internal.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Explorer;
using WpfStudio.Extensions.Host.Solutions;
using WpfStudio.Extensions.Tests.Host;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Explorer;

/// <summary>
/// What extensions for Solution Explorer ask of the IDE around it.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class ExplorerServicesTests(UiThread ui)
{
    private const string VsixKind = "82b43b9b-a64c-4715-b499-d71e9ca2bd60";

    [Fact]
    public Task ImageServiceNamesThePictureOfAFile() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var images = host.Service<SVsImageService, IVsImageService2>();

        var code = images.GetImageMonikerForFile(@"C:\a\One.cs");
        var same = images.GetImageMonikerForFile("Two.CS");
        var ignore = images.GetImageMonikerForFile(@"C:\a\.gitignore");

        Assert.Equal(code, same);
        Assert.NotEqual(code, ignore);
        Assert.Equal((".cs", ".gitignore"), (EntryPictures.Of(code)?.FileName, EntryPictures.Of(ignore)?.FileName));
    });

    [Theory]
    [InlineData("FolderClosed", "Folder")]
    [InlineData("LinkedFolderClosed", "Folder")]
    [InlineData("LinkedFolderOpened", "FolderOpen")]
    [InlineData("CheckedInNode", "Lock")]
    [InlineData("CheckedOutForEditNode", "Pencil")]
    [InlineData("PendingAddNode", "Plus")]
    [InlineData("PendingRenameNode", "Pencil")]
    public void PictureOfAStateOrAFolderLooksLikeOne(string name, string glyph) => Assert.Equal(glyph, KnownImages.GlyphOf(name));

    [Fact]
    public Task SolutionStandsAboveItsProjects() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        var items = host.Service<SComponentModel, IComponentModel>().GetService<IVsHierarchyItemManager>();
        var solution = host.Service<SVsSolution, IVsSolution>();

        var top = items.GetHierarchyItem((IVsHierarchy)solution, Microsoft.VisualStudio.VSConstants.VSITEMID_ROOT);
        var project = top.Children.First();
        var parent = project.Parent;
        await host.Workspace.CloseAsync();

        Assert.True(HierarchyUtilities.IsSolutionNode(top.HierarchyIdentity));
        Assert.False(HierarchyUtilities.IsProject(top.HierarchyIdentity));
        Assert.Equal(host.Workspace.PathOf("Sample.sln"), top.CanonicalName);
        Assert.Equal("App", project.Text);
        Assert.Same(top, parent);
        Assert.True(top.IsDisposed);
    });

    [Fact]
    public void ProjectTellsItsKindsAndWhatItCanDo()
    {
        var folder = Directory.CreateTempSubdirectory("wpfstudio-kinds-");
        try
        {
            var path = Path.Combine(folder.FullName, "Ext.csproj");
            File.WriteAllText(path, $$"""
                <Project>
                  <PropertyGroup><ProjectTypeGuids>{{{VsixKind}}};{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}</ProjectTypeGuids></PropertyGroup>
                  <ItemGroup><ProjectCapability Include="Own;Other" /><ProjectCapability Include="Third" /></ItemGroup>
                </Project>
                """);
            var manifest = Path.Combine(folder.FullName, "source.extension.vsixmanifest");
            var project = new IdeProject(path, "Ext") { IsSdkStyle = true, Files = [new IdeFile(manifest, "source.extension.vsixmanifest", "None")] };
            var words = ProjectKinds.CapabilitiesOf(project).Split(' ');

            Assert.Contains(new Guid(VsixKind), ProjectKinds.AllOf(project));
            Assert.All(["CSharp", "Managed", "CPS", "Vsix", "Own", "Other", "Third"], word => Assert.Contains(word, words));
            Assert.DoesNotContain("Vsix", ProjectKinds.CapabilitiesOf(project with { Files = [] }).Split(' '));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
