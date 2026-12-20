using System.Text;
using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

public sealed class ProjectPropertyDocumentTests
{
    // Raw literals take the line endings of the checkout, which are CRLF on Windows; the tests choose their own.
    private static readonly string SdkProject = """
        <Project Sdk="Microsoft.NET.Sdk">

          <!-- The application -->
          <PropertyGroup>
            <OutputType>WinExe</OutputType>
            <TargetFramework>net8.0-windows</TargetFramework>
            <Nullable>enable</Nullable>
            <UseWPF>true</UseWPF>
            <Description>Tom &amp; Jerry</Description>
          </PropertyGroup>

          <PropertyGroup Condition="'$(Configuration)' == 'Release'">
            <DebugType>none</DebugType>
          </PropertyGroup>

          <ItemGroup>
            <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.2" />
          </ItemGroup>

        </Project>
        """.ReplaceLineEndings("\n");

    private static readonly string LegacyProject = """
        <?xml version="1.0" encoding="utf-8"?>
        <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
          <Import Project="$(MSBuildExtensionsPath)\$(MSBuildToolsVersion)\Microsoft.Common.props" Condition="Exists('$(MSBuildExtensionsPath)\$(MSBuildToolsVersion)\Microsoft.Common.props')" />
          <PropertyGroup>
            <Configuration Condition=" '$(Configuration)' == '' ">Debug</Configuration>
            <OutputType>WinExe</OutputType>
            <RootNamespace>Legacy.App</RootNamespace>
            <AssemblyName>Legacy.App</AssemblyName>
            <TargetFrameworkVersion>v4.7.2</TargetFrameworkVersion>
          </PropertyGroup>
          <PropertyGroup Condition=" '$(Configuration)|$(Platform)' == 'Debug|AnyCPU' ">
            <PlatformTarget>AnyCPU</PlatformTarget>
            <Optimize>false</Optimize>
          </PropertyGroup>
          <PropertyGroup Condition=" '$(Configuration)|$(Platform)' == 'Release|AnyCPU' ">
            <PlatformTarget>AnyCPU</PlatformTarget>
            <Optimize>true</Optimize>
          </PropertyGroup>
          <ItemGroup>
            <Compile Include="App.xaml.cs" />
          </ItemGroup>
          <Import Project="$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
        </Project>
        """.ReplaceLineEndings("\n");

    private static IReadOnlyDictionary<string, string?> Changes(params (string Name, string? Value)[] changes) => changes.ToDictionary(c => c.Name, c => c.Value);

    [Fact]
    public void ReadsDeclaredValuesAndWhereTheyComeFrom()
    {
        var document = ProjectPropertyDocument.Parse(SdkProject);

        Assert.True(document.IsSdkStyle);
        Assert.Equal(new ProjectPropertyValue("Nullable", "enable", PropertySource.Project, null), document.Read("Nullable"));
        // MSBuild property names are not case-sensitive.
        Assert.Equal("enable", document.Read("nullable").Value);
        Assert.Equal("Tom & Jerry", document.Read("Description").Value);
        Assert.Equal(PropertySource.NotSet, document.Read("LangVersion").Source);
        var debugType = document.Read("DebugType");
        Assert.Equal(PropertySource.Conditioned, debugType.Source);
        Assert.False(debugType.IsEditable);
        Assert.Contains("edit the project file", debugType.Note);
    }

    [Fact]
    public void UpdatingAValueChangesOnlyItsText()
    {
        var document = ProjectPropertyDocument.Parse(SdkProject);

        var changed = document.Set("Nullable", "disable");

        Assert.Equal(SdkProject.Replace("<Nullable>enable</Nullable>", "<Nullable>disable</Nullable>"), changed);
    }

    [Fact]
    public void AddingAPropertyPutsItLastInTheFirstUnconditionedGroupWithItsSiblingsIndentation()
    {
        var changed = ProjectPropertyDocument.Parse(SdkProject).Set("LangVersion", "latest");

        Assert.Equal(SdkProject.Replace("<Description>Tom &amp; Jerry</Description>", "<Description>Tom &amp; Jerry</Description>\n    <LangVersion>latest</LangVersion>"), changed);
    }

    [Fact]
    public void RemovingAPropertyTakesItsWholeLine()
    {
        var changed = ProjectPropertyDocument.Parse(SdkProject).Set("UseWPF", null);

        Assert.Equal(SdkProject.Replace("    <UseWPF>true</UseWPF>\n", ""), changed);
        Assert.Equal(PropertySource.NotSet, ProjectPropertyDocument.Parse(changed).Read("UseWPF").Source);
    }

    [Fact]
    public void ValuesAreEscapedAsXml()
    {
        var changed = ProjectPropertyDocument.Parse(SdkProject).Set("Description", "a < b & c");

        Assert.Contains("<Description>a &lt; b &amp; c</Description>", changed);
        Assert.Equal("a < b & c", ProjectPropertyDocument.Parse(changed).Read("Description").Value);
    }

    [Fact]
    public void AConditionedPropertyCannotBeWritten()
    {
        var document = ProjectPropertyDocument.Parse(SdkProject);

        Assert.Throws<InvalidOperationException>(() => document.Set("DebugType", "portable"));
        // Removing a declaration the unconditioned groups do not have changes nothing.
        Assert.Equal(SdkProject, document.Set("DebugType", null));
    }

    [Fact]
    public void CrLfLineEndingsAndAByteOrderMarkAreKept()
    {
        var text = "\uFEFF" + SdkProject.Replace("\n", "\r\n");

        var changed = ProjectPropertyDocument.Parse(text).With(Changes(("Nullable", "warnings"), ("LangVersion", "12.0"), ("UseWPF", null)));

        Assert.StartsWith("\uFEFF<Project", changed);
        Assert.DoesNotContain("\n", changed.Replace("\r\n", ""));
        Assert.Contains("<Nullable>warnings</Nullable>\r\n", changed);
        Assert.Contains("    <LangVersion>12.0</LangVersion>\r\n  </PropertyGroup>", changed);
        Assert.DoesNotContain("UseWPF", changed);
        Assert.Null(ProjectPropertyDocument.Verify(text, changed, Changes(("Nullable", "warnings"), ("LangVersion", "12.0"), ("UseWPF", null))));
    }

    [Fact]
    public void TabsAndMixedIndentationAreFollowed()
    {
        const string text = "<Project Sdk=\"Microsoft.NET.Sdk\">\n\t<PropertyGroup>\n\t\t<OutputType>Exe</OutputType>\n   </PropertyGroup>\n</Project>\n";

        var changed = ProjectPropertyDocument.Parse(text).Set("Nullable", "enable");

        Assert.Equal("<Project Sdk=\"Microsoft.NET.Sdk\">\n\t<PropertyGroup>\n\t\t<OutputType>Exe</OutputType>\n\t\t<Nullable>enable</Nullable>\n   </PropertyGroup>\n</Project>\n", changed);
    }

    [Fact]
    public void AProjectWithoutAnUnconditionedGroupGetsOneFirst()
    {
        const string text = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <None Include=\"a.txt\" />\n  </ItemGroup>\n</Project>\n";

        var changed = ProjectPropertyDocument.Parse(text).Set("OutputType", "Exe");

        Assert.Equal("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n  </PropertyGroup>\n  <ItemGroup>\n    <None Include=\"a.txt\" />\n  </ItemGroup>\n</Project>\n", changed);
        Assert.Null(ProjectPropertyDocument.Verify(text, changed, Changes(("OutputType", "Exe"))));
    }

    [Fact]
    public void AnEmptyGroupAndASelfClosingPropertyAreFilledIn()
    {
        const string text = "<Project>\n  <PropertyGroup></PropertyGroup>\n</Project>";
        Assert.Equal("<Project>\n  <PropertyGroup>\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>", ProjectPropertyDocument.Parse(text).Set("Nullable", "enable"));

        const string selfClosing = "<Project>\n  <PropertyGroup>\n    <NoWarn />\n  </PropertyGroup>\n</Project>";
        Assert.Equal("<Project>\n  <PropertyGroup>\n    <NoWarn>CS1591</NoWarn>\n  </PropertyGroup>\n</Project>", ProjectPropertyDocument.Parse(selfClosing).Set("NoWarn", "CS1591"));
    }

    [Fact]
    public void CommentsInsideTheGroupAndElsewhereAreKept()
    {
        const string text = "<Project>\n  <PropertyGroup>\n    <!-- keep </PropertyGroup> me -->\n    <A>1</A> <!-- after A -->\n  </PropertyGroup>\n</Project>";

        var changed = ProjectPropertyDocument.Parse(text).With(Changes(("A", "2"), ("B", "3")));

        Assert.Equal("<Project>\n  <PropertyGroup>\n    <!-- keep </PropertyGroup> me -->\n    <A>2</A>\n    <B>3</B> <!-- after A -->\n  </PropertyGroup>\n</Project>", changed);
    }

    [Fact]
    public void APropertyHoldingCommentsIsReadOnly()
    {
        var document = ProjectPropertyDocument.Parse("<Project><PropertyGroup><NoWarn><!-- why -->CS1591</NoWarn></PropertyGroup></Project>");

        Assert.Equal(PropertySource.Complex, document.Read("NoWarn").Source);
        Assert.Throws<InvalidOperationException>(() => document.Set("NoWarn", "CS0618"));
    }

    [Fact]
    public void LegacyProjectsLoadAndAreEditable()
    {
        var document = ProjectPropertyDocument.Parse(LegacyProject);

        Assert.False(document.IsSdkStyle);
        Assert.Equal("v4.7.2", document.Read("TargetFrameworkVersion").Value);
        Assert.Equal(PropertySource.Conditioned, document.Read("Optimize").Source);
        Assert.Equal(PropertySource.Conditioned, document.Read("PlatformTarget").Source);
        // A property with a condition on itself is not something this page edits.
        Assert.Equal(PropertySource.Conditioned, document.Read("Configuration").Source);

        var changes = Changes(("TargetFrameworkVersion", "v4.8"), ("RootNamespace", "Legacy.Shell"), ("ApplicationIcon", @"Assets\app.ico"));
        var changed = document.With(changes);

        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Project ToolsVersion=\"15.0\"", changed);
        Assert.Contains("<TargetFrameworkVersion>v4.8</TargetFrameworkVersion>\n    <ApplicationIcon>Assets\\app.ico</ApplicationIcon>\n  </PropertyGroup>", changed);
        Assert.Null(ProjectPropertyDocument.Verify(LegacyProject, changed, changes));
        // The default namespace of the file stays on its root, and the new element is in it.
        Assert.Equal("Assets\\app.ico", ProjectPropertyDocument.Parse(changed).Read("ApplicationIcon").Value);
    }

    [Fact]
    public void AValueFromDirectoryBuildPropsIsShownAndCanBeOverridden()
    {
        var inherited = InheritedProperties.Parse(@"C:\repo\Directory.Build.props",
            "<Project><PropertyGroup><Nullable>enable</Nullable><LangVersion Condition=\"x\">preview</LangVersion></PropertyGroup></Project>");
        var document = ProjectPropertyDocument.Parse("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n  </PropertyGroup>\n</Project>", inherited);

        var nullable = document.Read("Nullable");
        Assert.Equal(PropertySource.Inherited, nullable.Source);
        Assert.Equal("enable", nullable.Value);
        Assert.True(nullable.IsEditable);
        Assert.Contains("Directory.Build.props", nullable.Note);
        Assert.Equal(PropertySource.NotSet, document.Read("LangVersion").Source);

        var overridden = ProjectPropertyDocument.Parse(document.Set("Nullable", "disable"), inherited);
        Assert.Equal(PropertySource.Project, overridden.Read("Nullable").Source);
        Assert.Equal("disable", overridden.Read("Nullable").Value);
        Assert.Equal("enable", overridden.Read("Nullable").InheritedValue);
        Assert.Null(overridden.Read("OutputType").InheritedValue);
        // Taking the override away shows the inherited value again.
        Assert.Equal(PropertySource.Inherited, ProjectPropertyDocument.Parse(overridden.Set("Nullable", null), inherited).Read("Nullable").Source);
    }

    [Fact]
    public void DirectoryBuildPropsIsFoundByWalkingUp()
    {
        var root = Directory.CreateTempSubdirectory("wpfstudio-props-");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "Directory.Build.props"), "<Project><PropertyGroup><Authors>Contoso</Authors></PropertyGroup></Project>");
            var project = Directory.CreateDirectory(Path.Combine(root.FullName, "src", "App"));

            var inherited = InheritedProperties.Find(project.FullName);

            Assert.NotNull(inherited);
            Assert.Equal("Contoso", inherited.Values["authors"]);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void VerifyCatchesAChangeThatTouchesAnythingElse()
    {
        var changed = SdkProject.Replace("<Nullable>enable</Nullable>", "<Nullable>disable</Nullable>");

        Assert.Null(ProjectPropertyDocument.Verify(SdkProject, changed, Changes(("Nullable", "disable"))));
        Assert.NotNull(ProjectPropertyDocument.Verify(SdkProject, changed, Changes(("Nullable", "warnings"))));
        Assert.NotNull(ProjectPropertyDocument.Verify(SdkProject, changed.Replace("8.4.2", "8.4.0"), Changes(("Nullable", "disable"))));
        Assert.NotNull(ProjectPropertyDocument.Verify(SdkProject, changed.Replace("<!-- The application -->", ""), Changes(("Nullable", "disable"))));
        Assert.NotNull(ProjectPropertyDocument.Verify(SdkProject, changed.Replace("</Project>", ""), Changes(("Nullable", "disable"))));
    }

    [Fact]
    public void SwitchingBetweenOneAndSeveralFrameworksMovesTheValueBetweenTheTwoProperties()
    {
        var multi = ProjectPropertyDocument.Parse(SdkProject).With(ProjectPropertyCatalog.FrameworkChanges("net8.0-windows; net48"));
        var document = ProjectPropertyDocument.Parse(multi);

        Assert.Equal(PropertySource.NotSet, document.Read("TargetFramework").Source);
        Assert.Equal("net8.0-windows;net48", document.Read("TargetFrameworks").Value);
        Assert.Equal("net8.0-windows;net48", ProjectPropertyCatalog.ReadFrameworks(document).Value);

        var single = ProjectPropertyDocument.Parse(document.With(ProjectPropertyCatalog.FrameworkChanges("net9.0-windows")));
        Assert.Equal(PropertySource.NotSet, single.Read("TargetFrameworks").Source);
        Assert.Equal("net9.0-windows", ProjectPropertyCatalog.ReadFrameworks(single).Value);
    }

    [Fact]
    public void FrameworksFromDirectoryBuildPropsAreShownReadOnly()
    {
        var inherited = InheritedProperties.Parse(@"C:\repo\Directory.Build.props",
            "<Project><PropertyGroup><TargetFrameworks>net8.0-windows;net48</TargetFrameworks></PropertyGroup></Project>");
        // Writing TargetFramework here, or removing the project's TargetFrameworks, would change nothing MSBuild uses.
        foreach (var text in new[] { SdkProject, "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n  </PropertyGroup>\n</Project>" })
        {
            var frameworks = ProjectPropertyCatalog.ReadFrameworks(ProjectPropertyDocument.Parse(text, inherited));
            Assert.False(frameworks.IsEditable);
            Assert.Equal("net8.0-windows;net48", frameworks.Value);
            Assert.Contains(@"C:\repo\Directory.Build.props", frameworks.Note);
        }
        // A project that declares TargetFrameworks itself overrides the inherited one and stays editable.
        var own = ProjectPropertyDocument.Parse(ProjectPropertyDocument.Parse(SdkProject).With(ProjectPropertyCatalog.FrameworkChanges("net8.0-windows;net9.0-windows")), inherited);
        Assert.True(ProjectPropertyCatalog.ReadFrameworks(own).IsEditable);
    }

    [Fact]
    public async Task AVerifiedWriteKeepsTheEncodingAndRefusesAFileThatChangedMeanwhile()
    {
        var folder = Directory.CreateTempSubdirectory("wpfstudio-write-");
        try
        {
            var path = Path.Combine(folder.FullName, "App.csproj");
            var text = SdkProject.Replace("\n", "\r\n");
            File.WriteAllBytes(path, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)]);
            var (read, _, exists) = await VerifiedFileWriter.ReadAsync(path, CancellationToken.None);
            Assert.True(exists);
            var changes = Changes(("Nullable", "disable"));
            var after = ProjectPropertyDocument.Parse(read).With(changes);

            await VerifiedFileWriter.WriteAsync(path, read, after, written => ProjectPropertyDocument.Verify(read, written, changes), CancellationToken.None);

            var bytes = File.ReadAllBytes(path);
            Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
            Assert.Equal(text.Replace("<Nullable>enable</Nullable>", "<Nullable>disable</Nullable>"), Encoding.UTF8.GetString(bytes[3..]));
            await Assert.ThrowsAsync<InvalidOperationException>(() => VerifiedFileWriter.WriteAsync(path, read, after, _ => null, CancellationToken.None));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task AWriteThatDoesNotVerifyIsRolledBack()
    {
        var folder = Directory.CreateTempSubdirectory("wpfstudio-write-");
        try
        {
            var path = Path.Combine(folder.FullName, "App.csproj");
            File.WriteAllText(path, SdkProject);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => VerifiedFileWriter.WriteAsync(path, SdkProject, "<Project />", _ => "not what was intended", CancellationToken.None));

            Assert.Contains("restored", error.Message);
            Assert.Equal(SdkProject, File.ReadAllText(path));
            Assert.Single(Directory.GetFiles(folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
