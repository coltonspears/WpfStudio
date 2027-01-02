using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

public sealed class CustomToolItemsTests
{
    private const string Project = @"C:\App\App.csproj";
    private const string Source = @"C:\App\Data\Words.txt";

    private const string Empty = """
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
          </PropertyGroup>

        </Project>
        """;

    [Fact]
    public void ToolAndItsOutputAreWrittenAndReadAgain()
    {
        var withTool = new CustomToolItems(Project, Empty).SetTool(Source, "None", "WordGenerator");
        Assert.NotNull(withTool);
        var withOutput = new CustomToolItems(Project, withTool.After).SetOutput(Source, @"C:\App\Data\Words.cs", "Compile");
        Assert.NotNull(withOutput);

        Assert.Equal(
            """
            <Project Sdk="Microsoft.NET.Sdk">

              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <None Update="Data\Words.txt">
                  <Generator>WordGenerator</Generator>
                  <LastGenOutput>Words.cs</LastGenOutput>
                </None>
              </ItemGroup>
              <ItemGroup>
                <Compile Update="Data\Words.cs">
                  <DesignTime>True</DesignTime>
                  <AutoGen>True</AutoGen>
                  <DependentUpon>Words.txt</DependentUpon>
                </Compile>
              </ItemGroup>

            </Project>
            """,
            withOutput.After);
        var read = new CustomToolItems(Project, withOutput.After);
        Assert.Equal(new CustomToolItem("WordGenerator", null, "Words.cs"), read.Find(Source));
        Assert.Null(read.SetOutput(Source, @"C:\App\Data\Words.cs", "Compile"));
        Assert.Null(read.SetTool(Source, "None", "WordGenerator"));
    }

    [Fact]
    public void TakingTheToolAwayLeavesNothingBehind()
    {
        var withTool = new CustomToolItems(Project, Empty).SetTool(Source, "None", "WordGenerator");
        Assert.NotNull(withTool);

        var without = new CustomToolItems(Project, withTool.After).SetTool(Source, "None", null);

        Assert.Equal(Empty, without?.After);
    }

    [Fact]
    public void ToolOfAListedItemIsChangedInPlace()
    {
        const string text = """
            <Project>
              <ItemGroup>
                <Content Include="Data/Words.txt" Generator="Old">
                  <CustomToolNamespace>Own.Words</CustomToolNamespace>
                </Content>
                <PackageReference Include="Some|Thing" />
              </ItemGroup>
            </Project>
            """;

        var change = new CustomToolItems(Project, text).SetTool(Source, "None", "New");

        Assert.Equal(text.Replace("\"Old\"", "\"New\"", StringComparison.Ordinal), change?.After);
        Assert.Equal(new CustomToolItem("Old", "Own.Words", null), new CustomToolItems(Project, text).Find(Source));
    }
}
