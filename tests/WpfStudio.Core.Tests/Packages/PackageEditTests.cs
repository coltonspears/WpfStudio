using WpfStudio.Core.Packages;

namespace WpfStudio.Core.Tests.Packages;

public sealed class PackageEditTests
{
    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <!-- <PackageReference Include="Newtonsoft.Json" Version="1.0.0" /> stays a comment -->
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <HumanizerVersion>2.14.1</HumanizerVersion>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference   Include="Newtonsoft.Json"   Version="12.0.1"   PrivateAssets='all' />
            <PackageReference Include="Humanizer.Core" Version="$(HumanizerVersion)" />
            <PackageReference Include="Serilog">
              <Version> 3.0.0 </Version>
            </PackageReference>
            <PackageReference Include="Polly" Version="[7.0,8.0)" />
          </ItemGroup>
          <ItemGroup Condition="'$(TargetFramework)' == 'net48'">
            <PackageReference Include="System.Text.Json" Version="8.0.0" />
          </ItemGroup>
          <Choose>
            <When Condition="'$(Configuration)' == 'Debug'">
              <ItemGroup><PackageReference Include="Dapper" Version="2.0.0" /></ItemGroup>
            </When>
          </Choose>
        </Project>
        """;

    [Fact]
    public void ChangingAVersionLeavesEveryOtherCharacterAsItWas()
    {
        var crlf = Project.Replace("\n", "\r\n", StringComparison.Ordinal);
        var edit = PackageReferenceText.SetReferenceVersion(crlf, "A.csproj", "newtonsoft.json", "13.0.4");
        Assert.Equal((1, 1), (edit.Changes, edit.Found));
        Assert.Equal(crlf.Replace("Version=\"12.0.1\"", "Version=\"13.0.4\"", StringComparison.Ordinal), edit.Text);
        // The commented-out reference is not an item.
        Assert.Contains("Version=\"1.0.0\" /> stays a comment", edit.Text);
    }

    [Fact]
    public void AVersionElementIsChangedInsideItsOwnWhiteSpace()
    {
        var edit = PackageReferenceText.SetReferenceVersion(Project, "A.csproj", "Serilog", "4.0.1");
        Assert.Equal(Project.Replace("<Version> 3.0.0 </Version>", "<Version> 4.0.1 </Version>", StringComparison.Ordinal), edit.Text);
    }

    [Theory]
    [InlineData("Humanizer.Core", "$(HumanizerVersion)")]
    [InlineData("Polly", "range [7.0,8.0)")]
    [InlineData("System.Text.Json", "condition Condition=\"'$(TargetFramework)' == 'net48'\"")]
    [InlineData("Dapper", "condition Condition=\"'$(Configuration)' == 'Debug'\"")]
    public void ComputedOrConditionedVersionsAreNamedAndLeftAlone(string id, string named)
    {
        var edit = PackageReferenceText.SetReferenceVersion(Project, "A.csproj", id, "9.9.9");
        Assert.Equal(Project, edit.Text);
        Assert.Equal((0, 1), (edit.Changes, edit.Found));
        Assert.Contains(named, Assert.Single(edit.Skipped));
        Assert.Contains("A.csproj", edit.Skipped[0]);
    }

    [Fact]
    public void AConditionOnAVersionElementLeavesTheReferenceAlone()
    {
        const string text = """
            <Project><ItemGroup><PackageReference Include="A">
              <Version Condition="'$(TargetFramework)' == 'net8.0'">1.0.0</Version>
              <Version Condition="'$(TargetFramework)' == 'net10.0'">2.0.0</Version>
            </PackageReference></ItemGroup></Project>
            """;
        var edit = PackageReferenceText.SetReferenceVersion(text, "P.csproj", "A", "3.0.0");
        Assert.Equal((text, 0, 1), (edit.Text, edit.Changes, edit.Found));
        Assert.Contains("condition Condition=\"'$(TargetFramework)' == 'net8.0'\"", Assert.Single(edit.Skipped));
        Assert.NotNull(Assert.Single(PackageReferenceText.ReadReferences(text)).Condition);
    }

    [Fact]
    public void AnAlreadyCurrentOrMissingPackageChangesNothing()
    {
        var same = PackageReferenceText.SetReferenceVersion(Project, "A.csproj", "Newtonsoft.Json", "12.0.1");
        Assert.Equal((Project, 0, 1), (same.Text, same.Changes, same.Found));
        var missing = PackageReferenceText.SetReferenceVersion(Project, "A.csproj", "Missing", "1.0.0");
        Assert.Equal((0, 0), (missing.Changes, missing.Found));
        Assert.Throws<ArgumentException>(() => PackageReferenceText.SetReferenceVersion(Project, "A.csproj", "Newtonsoft.Json", "1.*"));
    }

    [Fact]
    public void VersionOverrideWinsOverTheCentralVersion()
    {
        const string text = "<Project><ItemGroup><PackageReference Include=\"A\" VersionOverride=\"1.0.0\" /></ItemGroup></Project>";
        var edit = PackageReferenceText.SetReferenceVersion(text, "P.csproj", "A", "2.0.0");
        Assert.Equal(text.Replace("1.0.0", "2.0.0", StringComparison.Ordinal), edit.Text);
    }

    [Fact]
    public void CentralVersionsAreEditedInPackagesProps()
    {
        const string props = """
            <Project>
              <ItemGroup>
                <PackageVersion Include="Newtonsoft.Json" Version="12.0.1" />
                <GlobalPackageReference Include="Nerdbank.GitVersioning" Version="3.6.0" />
              </ItemGroup>
            </Project>
            """;
        Assert.Equal(props.Replace("12.0.1", "13.0.4", StringComparison.Ordinal), PackageReferenceText.SetCentralVersion(props, "Directory.Packages.props", "Newtonsoft.Json", "13.0.4").Text);
        Assert.Equal(props.Replace("3.6.0", "3.7.0", StringComparison.Ordinal), PackageReferenceText.SetCentralVersion(props, "Directory.Packages.props", "Nerdbank.GitVersioning", "3.7.0").Text);
        Assert.True(PackageReferenceText.HasCentralVersion(props, "newtonsoft.json"));
        Assert.False(PackageReferenceText.HasReference(props, "Newtonsoft.Json"));
    }

    [Fact]
    public void AddedReferencesFollowTheFilesIndentationAndLineEndings()
    {
        var crlf = Project.Replace("\n", "\r\n", StringComparison.Ordinal);
        var added = PackageReferenceText.AddReference(crlf, "Azure.Storage.Blobs", "12.20.0");
        Assert.Equal(crlf.Replace("<PackageReference Include=\"Polly\" Version=\"[7.0,8.0)\" />", "<PackageReference Include=\"Polly\" Version=\"[7.0,8.0)\" />\r\n    <PackageReference Include=\"Azure.Storage.Blobs\" Version=\"12.20.0\" />", StringComparison.Ordinal), added);
    }

    [Fact]
    public void AProjectWithoutReferencesGetsAnItemGroupBeforeItsEnd()
    {
        const string text = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";
        Assert.Equal("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n\n  <ItemGroup>\n    <PackageReference Include=\"A\" />\n  </ItemGroup>\n</Project>\n",
            PackageReferenceText.AddReference(text, "A", null));
        Assert.Equal("<Project><ItemGroup><PackageVersion Include=\"A\" Version=\"1.0.0\" /></ItemGroup></Project>", PackageReferenceText.AddCentralVersion("<Project></Project>", "A", "1.0.0"));
    }

    [Fact]
    public void RemovingVersionsKeepsTheRestOfTheElement()
    {
        var edit = PackageReferenceText.RemoveReferenceVersions(Project, "A.csproj");
        Assert.Equal(1, edit.Changes);
        Assert.Contains("<PackageReference   Include=\"Newtonsoft.Json\"   PrivateAssets='all' />", edit.Text);
        Assert.Equal(5, edit.Skipped.Count); // the property, the Version element, the range and both conditions
    }

    [Fact]
    public void CentralManagementIsFoundInTheProjectOrTheFilesAboveIt()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var root = Path.Combine(Path.GetTempPath(), "cpm-detect");
        string? Read(string path) => files.GetValueOrDefault(Path.GetFullPath(path));
        var project = Path.Combine(root, "src", "App", "App.csproj");
        files[project] = "<Project />";
        Assert.Equal(new CentralPackageInfo(false, null), CentralPackageManagement.Detect(project, Read));
        var props = Path.Combine(root, "Directory.Packages.props");
        files[props] = "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>";
        Assert.Equal(new CentralPackageInfo(true, props), CentralPackageManagement.Detect(project, Read));
        files[project] = "<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>";
        Assert.False(CentralPackageManagement.Detect(project, Read).IsEnabled);
        files[project] = "<Project />";
        files[props] = "<Project />";
        files[Path.Combine(root, "src", "Directory.Build.props")] = "<Project><PropertyGroup><ManagePackageVersionsCentrally> True </ManagePackageVersionsCentrally></PropertyGroup></Project>";
        Assert.True(CentralPackageManagement.Detect(project, Read).IsEnabled);
    }
}
