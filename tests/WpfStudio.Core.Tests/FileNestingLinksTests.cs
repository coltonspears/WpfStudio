using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.Core.Tests;

public sealed class FileNestingLinksTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio-Nesting-").FullName;
    private string ProjectPath => Path.Combine(_root, "Shop", "Shop.csproj");
    private string Folder(params string[] parts) => Path.Combine([_root, "Shop", .. parts]);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ReadsDependentUponFromElementsAndAttributesOfIncludeAndUpdateItems()
    {
        var links = FileNestingLinks.Parse(ProjectPath, """
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <ItemGroup>
                <Compile Include="Properties\Resources.Designer.cs">
                  <AutoGen>True</AutoGen>
                  <DependentUpon>Resources.resx</DependentUpon>
                </Compile>
                <Compile Update="Views/Report.cs" DependentUpon="Report.rdlc" />
                <None Include="App.config" />
              </ItemGroup>
            </Project>
            """);
        Assert.Equal(2, links.Count);
        Assert.Equal("Resources.resx", links.InFolder(Folder("Properties"))!["resources.designer.cs"]);
        Assert.Equal("Report.rdlc", links.InFolder(Folder("Views"))!["Report.cs"]);
        Assert.Null(links.InFolder(Folder()));
    }

    [Fact]
    public void LeavesOutPatternsPropertiesAndLinksToOtherFolders()
    {
        var links = FileNestingLinks.Parse(ProjectPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <Compile Update="**\*.Designer.cs" DependentUpon="%(Filename).resx" />
                <Compile Update="$(Generated)\Model.cs" DependentUpon="Model.tt" />
                <Compile Update="Model.cs" DependentUpon="$(Template)" />
                <Compile Update="Views\Shared.cs" DependentUpon="..\Shared.xaml" />
                <Compile Update="Views\Other.cs"><DependentUpon>  </DependentUpon></Compile>
                <Compile Update="A.cs;B.cs" DependentUpon="Owner.cs" />
              </ItemGroup>
            </Project>
            """);
        var root = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(links.InFolder(Folder()));
        Assert.Equal(["A.cs", "B.cs"], root.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Null(links.InFolder(Folder("Views")));
    }

    [Theory]
    [InlineData("<Project><ItemGroup><Compile Include=\"A.cs\" /></ItemGroup></Project>")]
    [InlineData("<Project><ItemGroup><Compile Include=\"A.cs\"><DependentUpon>B.cs</DependentUpon>")]
    [InlineData("")]
    public void AProjectWithoutReadableLinksHasNone(string text) => Assert.Equal(0, FileNestingLinks.Parse(ProjectPath, text).Count);

    [Fact]
    public void ReadsTheProjectFileFromDiskAndToleratesAMissingOne()
    {
        Assert.Same(FileNestingLinks.None, FileNestingLinks.Read(ProjectPath));
        Directory.CreateDirectory(Folder());
        File.WriteAllText(ProjectPath, "<Project><ItemGroup><EmbeddedResource Include=\"Strings.resx\" /><Compile Include=\"Strings.cs\"><DependentUpon>Strings.resx</DependentUpon></Compile></ItemGroup></Project>");
        var links = FileNestingLinks.Read(ProjectPath);
        var plan = FileNestingRules.Plan(["Strings.cs", "Strings.resx"], FileNestingMode.VisualStudio, links.InFolder(Folder()));
        Assert.Equal("Strings.resx", plan.ParentOf("Strings.cs"));
    }

    [Fact]
    public async Task TheChosenModeIsSavedAndReadBack()
    {
        var store = new FileNestingStore(Path.Combine(_root, "state"));
        Assert.Null(store.Read());
        await store.SaveAsync(FileNestingMode.WithPartialFiles);
        Assert.Equal(FileNestingMode.WithPartialFiles, store.Read());
        await store.SaveAsync(FileNestingMode.Off);
        Assert.Equal(FileNestingMode.Off, new FileNestingStore(Path.Combine(_root, "state")).Read());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"Mode\":\"Sideways\"}")]
    [InlineData("{\"Mode\":42}")]
    [InlineData("null")]
    public void AnUnreadableSavedModeLeavesTheDefault(string text)
    {
        Directory.CreateDirectory(Path.Combine(_root, "state"));
        File.WriteAllText(Path.Combine(_root, "state", "file-nesting.json"), text);
        Assert.Null(new FileNestingStore(Path.Combine(_root, "state")).Read());
    }
}
