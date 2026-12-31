using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Tests;

/// <summary>Adding, renaming and removing the items of a project file that names its files, with the file's own formatting kept.</summary>
public sealed class ProjectItemEditTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "WpfStudio-ItemEdits", "Legacy");
    private static readonly string ProjectPath = Path.Combine(Root, "Legacy.csproj");
    private static string At(params string[] parts) => Path.Combine([Root, .. parts]);

    private static readonly string Legacy = """
        <?xml version="1.0" encoding="utf-8"?>
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <PropertyGroup>
            <ProjectGuid>{11111111-2222-3333-4444-555555555555}</ProjectGuid>
            <RootNamespace>Legacy</RootNamespace>
          </PropertyGroup>
          <ItemGroup>
            <Reference Include="System" />
          </ItemGroup>
          <ItemGroup>
            <Compile Include="App.xaml.cs">
              <DependentUpon>App.xaml</DependentUpon>
              <SubType>Code</SubType>
            </Compile>
            <Compile Include="Models\Customer.cs" />
            <Compile Include="Views\CustomerView.xaml.cs">
              <DependentUpon>CustomerView.xaml</DependentUpon>
            </Compile>
          </ItemGroup>
          <ItemGroup>
            <Page Include="Views\CustomerView.xaml">
              <SubType>Designer</SubType>
              <Generator>MSBuild:Compile</Generator>
            </Page>
          </ItemGroup>
          <Import Project="$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
        </Project>
        """.ReplaceLineEndings("\n");

    private static ProjectFileEditor Editor(string? text = null) => new(ProjectPath, text ?? Legacy);
    // The repository checks out with the system's line endings, so literal blocks are compared with \n whatever they were checked out as.
    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    [Fact]
    public void ANewClassIsListedBesideTheOtherCompileItemsAtTheirIndentation()
    {
        var change = Editor().AddItems([At("Models", "Order.cs")], everyFile: true)!;

        Assert.Equal(Legacy, change.Before);
        Assert.Equal(Legacy.Replace(Lf("""
                </Compile>
              </ItemGroup>
              <ItemGroup>
                <Page
            """), Lf("""
                </Compile>
                <Compile Include="Models\Order.cs" />
              </ItemGroup>
              <ItemGroup>
                <Page
            """)), change.After);
        Assert.Equal("List Order.cs in the project", change.Summary);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", change.After);
    }

    [Fact]
    public void AViewAndItsCodeBehindAreListedAsVisualStudioListsThem()
    {
        var change = Editor().AddItems([At("Views", "OrderView.xaml"), At("Views", "OrderView.xaml.cs")], everyFile: true)!;

        Assert.Contains(Lf("""
                <Page Include="Views\OrderView.xaml">
                  <SubType>Designer</SubType>
                  <Generator>MSBuild:Compile</Generator>
                </Page>
              </ItemGroup>
            """), change.After);
        Assert.Contains(Lf("""
                <Compile Include="Views\OrderView.xaml.cs">
                  <DependentUpon>OrderView.xaml</DependentUpon>
                  <SubType>Code</SubType>
                </Compile>
              </ItemGroup>
            """), change.After);
        Assert.Equal("List 2 files in the project", change.Summary);
    }

    [Fact]
    public void AFileOfAKindTheProjectDoesNotListYetGetsItsOwnItemGroupAfterTheLastOne()
    {
        var change = Editor().AddItems([At("notes.txt"), At("Assets", "logo.png")], everyFile: true)!;

        Assert.Contains(Lf("""
                </Page>
              </ItemGroup>
              <ItemGroup>
                <None Include="notes.txt" />
              </ItemGroup>
              <ItemGroup>
                <Resource Include="Assets\logo.png" />
              </ItemGroup>
              <Import Project
            """), change.After);
    }

    [Fact]
    public void AFileThatIsListedAlreadyIsNotListedTwice()
    {
        Assert.Null(Editor().AddItems([At("Models", "Customer.cs")], everyFile: true));
        Assert.Null(Editor().AddItems([At("models", "CUSTOMER.cs")], everyFile: true));
    }

    [Fact]
    public void AnSdkProjectListsOnlyWhatItsTurnedOffGlobsWouldMiss()
    {
        const string sdk = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0-windows</TargetFramework>\n  </PropertyGroup>\n</Project>\n";
        string[] files = [At("Order.cs"), At("OrderView.xaml"), At("notes.txt")];
        Assert.Null(new ProjectFileEditor(ProjectPath, sdk).AddItems(files, everyFile: false, new("Legacy", false, false, false, true, true, true)));
        Assert.Null(new ProjectFileEditor(ProjectPath, sdk).AddItems(files, everyFile: false));

        var change = new ProjectFileEditor(ProjectPath, sdk).AddItems(files, everyFile: false, new("Legacy", false, false, false, DefaultCompileItems: false, DefaultPageItems: true, true))!;
        Assert.Equal("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0-windows</TargetFramework>\n  </PropertyGroup>\n  <ItemGroup>\n    <Compile Include=\"Order.cs\" />\n  </ItemGroup>\n</Project>\n", change.After);
    }

    [Fact]
    public void WindowsLineEndingsSurviveAnEdit()
    {
        var windows = Legacy.ReplaceLineEndings("\r\n");
        var change = Editor(windows).AddItems([At("Models", "Order.cs")], everyFile: true)!;
        Assert.DoesNotContain("\n", change.After.Replace("\r\n", ""));
        Assert.Contains("    <Compile Include=\"Models\\Order.cs\" />\r\n  </ItemGroup>", change.After);
    }

    [Fact]
    public void RenamingAViewRenamesItsItemAndWhatDependsOnIt()
    {
        var editor = Editor();
        editor.RenameItems(At("Views", "CustomerView.xaml"), At("Views", "ClientView.xaml"));
        var change = editor.RenameItems(At("Views", "CustomerView.xaml.cs"), At("Views", "ClientView.xaml.cs"))!;

        Assert.Equal(Legacy.Replace("Views\\CustomerView.xaml.cs", "Views\\ClientView.xaml.cs").Replace("<DependentUpon>CustomerView.xaml<", "<DependentUpon>ClientView.xaml<")
            .Replace("<Page Include=\"Views\\CustomerView.xaml\">", "<Page Include=\"Views\\ClientView.xaml\">"), change.After);
        Assert.Empty(editor.Notes);
    }

    [Fact]
    public void MovingAFileKeepsWhatDependsOnItByNameAlone()
    {
        var change = Editor().RenameItems(At("Models", "Customer.cs"), At("Domain", "People", "Customer.cs"))!;
        Assert.Equal(Legacy.Replace("Models\\Customer.cs", "Domain\\People\\Customer.cs"), change.After);
        Assert.Equal("Rename Customer.cs to Customer.cs in the project", change.Summary);
    }

    [Fact]
    public void RenamingAFolderRenamesEveryItemInIt()
    {
        var change = Editor().RenameItems(At("Views"), At("Screens"))!;
        Assert.Equal(Legacy.Replace("Views\\", "Screens\\"), change.After);
        Assert.Null(Editor().RenameItems(At("Nowhere"), At("Somewhere")));
    }

    [Fact]
    public void RemovingAFileRemovesItsItemAndTheLineItStoodOn()
    {
        var change = Editor().RemoveItems([At("Models", "Customer.cs")])!;
        Assert.Equal(Legacy.Replace("    <Compile Include=\"Models\\Customer.cs\" />\n", ""), change.After);
        Assert.Equal("Remove Customer.cs from the project", change.Summary);
    }

    [Fact]
    public void RemovingAFolderRemovesItsItemsAndAnItemGroupLeftEmpty()
    {
        var change = Editor().RemoveItems([At("Views")])!;
        Assert.DoesNotContain("CustomerView", change.After);
        Assert.DoesNotContain("<Page", change.After);
        // The group that only held the page is gone with it; the others stand as they were.
        Assert.Equal(2, change.After.Split("<ItemGroup>").Length - 1);
        Assert.Contains("    <Compile Include=\"Models\\Customer.cs\" />\n  </ItemGroup>\n  <Import", change.After);
    }

    [Fact]
    public void ExplicitItemsOfAnSdkProjectFollowARenameAndPatternsAreReported()
    {
        const string sdk = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <Compile Remove="Legacy\Old.cs;Legacy\Older.cs" />
                <None Include="Legacy\Old.cs" Link="Archive\Old.cs" />
                <Compile Include="$(Shared)\Old.cs" />
                <Compile Remove="Generated\**\*.cs" />
              </ItemGroup>
            </Project>
            """;
        var editor = new ProjectFileEditor(ProjectPath, sdk);
        var change = editor.RenameItems(At("Legacy", "Old.cs"), At("Legacy", "Ancient.cs"))!;

        Assert.Contains("<Compile Remove=\"Legacy\\Ancient.cs;Legacy\\Older.cs\" />", change.After);
        Assert.Contains("<None Include=\"Legacy\\Ancient.cs\" Link=\"Archive\\Old.cs\" />", change.After);
        Assert.Contains("<Compile Include=\"$(Shared)\\Old.cs\" />", change.After);
        Assert.Contains("<Compile Remove=\"Generated\\**\\*.cs\" />", change.After);
        var note = Assert.Single(editor.Notes);
        Assert.Contains("$(Shared)\\Old.cs", note);
        Assert.Contains("may still name Old.cs", note);

        var removal = new ProjectFileEditor(ProjectPath, sdk).RemoveItems([At("Legacy", "Old.cs")])!;
        Assert.Contains("<Compile Remove=\"Legacy\\Older.cs\" />", removal.After);
        Assert.DoesNotContain("<None Include", removal.After);
    }

    [Fact]
    public void AProjectReferenceIsWrittenWithItsNameAndGuid()
    {
        var library = Path.Combine(Path.GetDirectoryName(Root)!, "Library", "Library.csproj");
        var editor = Editor();
        Assert.Equal("{11111111-2222-3333-4444-555555555555}", editor.DeclaredProjectGuid);
        var change = editor.AddProjectReference(library, "{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}")!;

        Assert.Contains(Lf("""
                </Page>
              </ItemGroup>
              <ItemGroup>
                <ProjectReference Include="..\Library\Library.csproj">
                  <Project>{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}</Project>
                  <Name>Library</Name>
                </ProjectReference>
              </ItemGroup>
              <Import
            """), change.After);
        Assert.Equal([library], editor.ProjectReferences());
        Assert.Null(editor.AddProjectReference(library));

        var removed = new ProjectFileEditor(ProjectPath, change.After).RemoveItems([library])!;
        Assert.Equal(Legacy, removed.After);
    }

    private static string Sdk(string items) => $"<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n{items}</Project>\n";

    [Fact]
    public void ExcludingFromAProjectThatFindsItsFilesWritesRemoveAndIncludingTakesItBack()
    {
        var before = Sdk("");
        var excluded = new ProjectFileEditor(ProjectPath, before).ExcludeItems([At("Models", "Order.cs"), At("Views", "Main.xaml"), At("logo.png")], [At("Old")], everyFile: false)!.After;
        Assert.Contains("  <ItemGroup>\n    <Compile Remove=\"Models\\Order.cs\" />\n    <Compile Remove=\"Old\\**\" />\n  </ItemGroup>\n", excluded, StringComparison.Ordinal);
        Assert.Contains("<Page Remove=\"Views\\Main.xaml\" />", excluded, StringComparison.Ordinal);
        Assert.Contains("<None Remove=\"logo.png\" />", excluded, StringComparison.Ordinal);
        Assert.Null(new ProjectFileEditor(ProjectPath, excluded).ExcludeItems([At("Models", "Order.cs")], [At("Old")], everyFile: false));

        var included = new ProjectFileEditor(ProjectPath, excluded).IncludeItems([At("Models", "Order.cs"), At("Views", "Main.xaml"), At("logo.png")], [At("Old")], everyFile: false)!.After;
        Assert.Equal(before, included);
    }

    [Fact]
    public void AFileThatAPatternLeavesOutIsListedAfterIt()
    {
        var before = Sdk("  <ItemGroup>\n    <Compile Remove=\"Old\\**\\*.cs\" />\n  </ItemGroup>\n");
        var included = new ProjectFileEditor(ProjectPath, before).IncludeItems([At("Old", "Deep", "Order.cs")], [], everyFile: false)!.After;
        Assert.Equal(Sdk("  <ItemGroup>\n    <Compile Remove=\"Old\\**\\*.cs\" />\n  </ItemGroup>\n  <ItemGroup>\n    <Compile Include=\"Old\\Deep\\Order.cs\" />\n  </ItemGroup>\n"), included);
        Assert.Null(new ProjectFileEditor(ProjectPath, before).IncludeItems([At("New", "Order.cs")], [], everyFile: false));
    }

    [Fact]
    public void AFileKeepsItsBuildActionWhileItIsExcluded()
    {
        var before = Sdk(Group("""<Resource Include="Images\logo.png" />""", """<Content Include="data.json" CopyToOutputDirectory="PreserveNewest" />"""));
        var excluded = Editor(before).ExcludeItems([At("Images", "logo.png"), At("data.json")], [], everyFile: false)!.After;
        Assert.Contains(Group("""<Resource Include="Images\logo.png" />""", """<Resource Remove="Images\logo.png" />""",
            """<Content Include="data.json" CopyToOutputDirectory="PreserveNewest" />""", """<Content Remove="data.json" />"""), excluded, StringComparison.Ordinal);
        Assert.Contains("""<None Remove="Images\logo.png" />""", excluded, StringComparison.Ordinal);
        Assert.Null(Editor(excluded).ExcludeItems([At("Images", "logo.png"), At("data.json")], [], everyFile: false));
        Assert.Equal(before, Editor(excluded).IncludeItems([At("Images", "logo.png"), At("data.json")], [], everyFile: false)!.After);

        // With its folder, and out of a folder that stays out.
        var folder = Editor(before).ExcludeItems([], [At("Images")], everyFile: false)!.After;
        Assert.Contains("""<Resource Remove="Images\logo.png" />""", folder, StringComparison.Ordinal);
        Assert.Equal(before, Editor(folder).IncludeItems([At("Images", "logo.png")], [At("Images")], everyFile: false)!.After);
        var alone = Editor(folder).IncludeItems([At("Images", "logo.png")], [], everyFile: false)!.After;
        Assert.DoesNotContain("<Resource Remove", alone, StringComparison.Ordinal);
        Assert.DoesNotContain("<None Include", alone, StringComparison.Ordinal);

        // One that is deleted is gone altogether.
        Assert.DoesNotContain("logo.png", Editor(excluded).RemoveItems([At("Images", "logo.png")])!.After, StringComparison.Ordinal);
    }

    [Fact]
    public void ABuildActionSetHereOutlastsExcluding()
    {
        var set = ProjectFileEditor.SetBuildAction(ProjectPath, Sdk(Group("""<Resource Include="logo.png" />""")), At("logo.png"), "Content").After;
        var excluded = Editor(set).ExcludeItems([At("logo.png")], [], everyFile: false)!.After;
        var included = Editor(excluded).IncludeItems([At("logo.png")], [], everyFile: false)!.After;
        Assert.Contains("""<Content Include="logo.png" />""", included, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove=", included, StringComparison.Ordinal);
        Assert.DoesNotContain("<Resource", included, StringComparison.Ordinal);
    }

    [Fact]
    public void ALegacyProjectStopsListingAFileAndListsItAgain()
    {
        var excluded = new ProjectFileEditor(ProjectPath, Legacy).ExcludeItems([At("Models", "Customer.cs")], [], everyFile: true)!.After;
        Assert.DoesNotContain("Customer.cs", excluded, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove", excluded, StringComparison.Ordinal);
        Assert.Contains("<Compile Include=\"Models\\Customer.cs\" />", new ProjectFileEditor(ProjectPath, excluded).IncludeItems([At("Models", "Customer.cs")], [], everyFile: true)!.After, StringComparison.Ordinal);
    }

    private static string Group(params string[] items) => $"  <ItemGroup>\n{string.Concat(items.Select(item => $"    {item}\n"))}  </ItemGroup>\n";

    [Fact]
    public void AnItemKeepsWhatItTakesInWhenNothingIsLeftOutOfItAnyMore()
    {
        var assets = Sdk(Group("""<Content Include="Assets\**" Exclude="Assets\Source\**" />"""));
        Assert.Equal(Sdk(Group("""<Content Include="Assets\**" />""")), Editor(assets).RemoveItems([At("Assets", "Source")])!.After);

        // Back in through the pattern, and not listed besides.
        var code = Sdk(Group("""<Compile Include="**\*.cs" Exclude="Foo.cs" />"""));
        Assert.Equal(Sdk(Group("""<Compile Include="**\*.cs" />""")), Editor(code).IncludeItems([At("Foo.cs")], [], everyFile: true)!.After);
    }

    [Fact]
    public void WhatIsLeftOutStaysSoWhenItsFolderIsRenamedOrMoved()
    {
        var before = Sdk(Group("""<Compile Remove="Old\**" />""", """<Page Remove="Old/Views/**/*.xaml" />""", """<Compile Remove="Older\**" />"""));
        Assert.Equal(Sdk(Group("""<Compile Remove="Archive\**" />""", """<Page Remove="Archive\Views\**\*.xaml" />""", """<Compile Remove="Older\**" />""")),
            Editor(before).RenameItems(At("Old"), At("Archive"))!.After);
        Assert.Contains("""<Page Remove="Old\Windows\**\*.xaml" />""", Editor(before).RenameItems(At("Old", "Views"), At("Old", "Windows"))!.After, StringComparison.Ordinal);
    }

    [Fact]
    public void APackageNamedLikeAFolderIsNotPartOfIt()
    {
        var packages = Group("""<PackageReference Include="AutoMapper" Version="14.0.0" />""", """<Reference Include="AutoMapper" />""", """<Using Include="AutoMapper" />""");
        var project = Group("""<ProjectReference Include="AutoMapper\Tests\Tests.csproj" />""");
        var excluded = Editor(Sdk(packages + project)).ExcludeItems([], [At("AutoMapper")], everyFile: false)!.After;
        Assert.Contains(packages, excluded, StringComparison.Ordinal);
        Assert.Contains(project, excluded, StringComparison.Ordinal);
        Assert.Null(Editor(Sdk(packages)).RemoveItems([At("AutoMapper")]));
        Assert.Null(Editor(Sdk(packages)).RenameItems(At("AutoMapper"), At("Mapping")));
    }

    [Fact]
    public void AFileOrFolderThatAPatternTakesInIsTakenOutAfterIt()
    {
        var images = Group("""<Resource Include="Images\*.png" />""");
        var excluded = Editor(Sdk(images)).ExcludeItems([At("Images", "logo.png")], [], everyFile: false)!.After;
        Assert.Contains(Group("""<Resource Include="Images\*.png" />""", """<Resource Remove="Images\logo.png" />"""), excluded, StringComparison.Ordinal);
        Assert.Equal(Sdk(images), Editor(excluded).IncludeItems([At("Images", "logo.png")], [], everyFile: false)!.After);

        var assets = Group("""<Resource Include="Assets\**\*.png" />""");
        Assert.Contains(Group("""<Resource Include="Assets\**\*.png" />""", """<Resource Remove="Assets\Old\**" />"""),
            Editor(Sdk(assets)).ExcludeItems([], [At("Assets", "Old")], everyFile: false)!.After, StringComparison.Ordinal);
        Assert.DoesNotContain("<Resource", Editor(Sdk(assets)).ExcludeItems([], [At("Assets")], everyFile: false)!.After, StringComparison.Ordinal);
        // A pattern that does not look into folders has nothing to do with one.
        Assert.DoesNotContain("<Resource Remove", Editor(Sdk(images)).ExcludeItems([], [At("Images", "Old")], everyFile: false)!.After, StringComparison.Ordinal);
    }

    [Fact]
    public void AFolderIsIncludedWhateverLeftItOut()
    {
        string[] files = [At("Old", "A.cs"), At("Old", "Deep", "B.cs")];
        Assert.Equal(Sdk(""), Editor(Sdk(Group("""<Compile Remove="Old/**/*.cs" />"""))).IncludeItems(files, [At("Old")], everyFile: false)!.After);

        // One inside a folder that stays out, and one of a project that lists its files.
        var deep = Editor(Sdk(Group("""<Compile Remove="Old\**" />"""))).IncludeItems([files[1]], [At("Old", "Deep")], everyFile: false)!;
        Assert.Contains("""<Compile Include="Old\Deep\B.cs" />""", deep.After, StringComparison.Ordinal);
        Assert.Contains("""<Compile Remove="Old\**" />""", deep.After, StringComparison.Ordinal);
        var listed = Editor().IncludeItems(files, [At("Old")], everyFile: true)!;
        Assert.Contains("""<Compile Include="Old\A.cs" />""", listed.After, StringComparison.Ordinal);
        Assert.Contains("""<Compile Include="Old\Deep\B.cs" />""", listed.After, StringComparison.Ordinal);
        Assert.Contains("Old", listed.Summary, StringComparison.Ordinal);
    }
}
