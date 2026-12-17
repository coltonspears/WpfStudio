using WpfStudio.Core.Projects;

namespace WpfStudio.Core.Tests;

/// <summary>The project templates read from <c>dotnet new</c>, the frameworks offered, the reference checklist's circles, and the dotnet commands.</summary>
public sealed class ProjectCommandTests
{
    private const string Sdk8List = """
        These templates matched your input: --type project, --language C#

        Template Name                                 Short Name                  Language    Tags
        --------------------------------------------  --------------------------  ----------  ---------------------------------
        ASP.NET Core Empty                            web                         [C#],F#     Web/Empty
        Class Library                                 classlib                    [C#],F#,VB  Common/Library
        Console App                                   console                     [C#],F#,VB  Common/Console
        F# only thing                                 fsthing                     F#          Common/Fun
        WPF Application                               wpf                         [C#],VB     Common/WPF
        WPF Class Library                             wpflib                      [C#],VB     Common/WPF
        xUnit Test Project                            xunit                       [C#],F#,VB  Test/xUnit
        """;

    // Older SDKs headed the first column "Templates" and some list a Type column.
    private const string OlderList = """
        Templates                                         Short Name               Language          Type       Tags
        --------------------------------------------      -------------------      ------------      -------    ----------------
        Console Application                               console                  [C#],F#,VB        project    Common/Console
        dotnet gitignore file                             gitignore                                  item       Config
        Worker Service                                    worker                   [C#],F#           project    Common/Worker/Web
        Windows Forms App                                 winforms,wf              [C#],VB           project    Common/WinForms

        Examples:
            dotnet new console
        """;

    [Fact]
    public void TemplatesAreReadByWhereTheHeadingsStandWithWpfFirst()
    {
        var templates = DotNetTemplates.ParseList(Sdk8List.Replace("\n", "\r\n"));
        Assert.Equal(["wpf", "wpflib", "classlib", "console", "xunit", "web"], templates.Select(template => template.ShortName));
        Assert.Equal("WPF Application", templates[0].Name);
        Assert.Equal("Common/WPF", templates[0].Tags);
    }

    [Fact]
    public void AnOlderListKeepsProjectsOnlyAndTakesTheFirstShortName()
    {
        var templates = DotNetTemplates.ParseList(OlderList);
        Assert.Equal(["console", "worker", "winforms"], templates.Select(template => template.ShortName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("No templates found matching: 'project'.")]
    [InlineData("Name  Short\nwpf   wpf")]
    public void TextWithoutATableGivesNoTemplatesSoTheBuiltInListIsUsed(string output)
    {
        Assert.Empty(DotNetTemplates.ParseList(output));
        Assert.Contains(DotNetTemplates.BuiltIn, template => template.ShortName == "wpf");
        Assert.Equal(10, DotNetTemplates.BuiltIn.Count);
    }

    [Fact]
    public void FrameworksAreOnePerMajorVersionNewestFirst()
    {
        Assert.Equal(["net10.0", "net9.0", "net8.0"], DotNetTemplates.TargetFrameworks(["10.0.100", "9.0.300", "8.0.410"], ["8.0.16", "9.0.5", "3.1.32", "10.0.0-rc.2.25502.107"]));
        Assert.Empty(DotNetTemplates.TargetFrameworks([], ["3.1.32"]));
    }

    [Fact]
    public void ANewProjectIsCreatedWithItsFrameworkOnlyWhenOneIsChosen()
    {
        var folder = Path.Combine(Path.GetTempPath(), "My Shop", "Shop.Core");
        Assert.Equal(["new", "classlib", "--name", "Shop.Core", "--output", folder, "--framework", "net8.0"], DotNetTemplates.NewProjectArguments("classlib", "Shop.Core", folder, "net8.0"));
        Assert.Equal(["new", "wpf", "--name", "Shop", "--output", folder], DotNetTemplates.NewProjectArguments("wpf", "Shop", folder, null));
    }

    [Fact]
    public void SolutionAndReferenceCommandsPassEachPathAsItsOwnArgument()
    {
        var solution = Path.Combine(Path.GetTempPath(), "My Shop", "Shop.slnx");
        var app = Path.Combine(Path.GetTempPath(), "My Shop", "Shop.App", "Shop.App.csproj");
        var core = Path.Combine(Path.GetTempPath(), "My Shop", "Shop.Core", "Shop.Core.csproj");
        Assert.Equal(["sln", solution, "add", core], DotNetCommands.AddToSolution(solution, core));
        Assert.Equal(["sln", solution, "remove", core], DotNetCommands.RemoveFromSolution(solution, core));
        Assert.Equal(["add", app, "reference", core], DotNetCommands.AddReference(app, [core]));
        Assert.Equal(["remove", app, "reference", core], DotNetCommands.RemoveReference(app, [core]));
        Assert.True(DotNetCommands.IsSolution(solution));
        Assert.True(DotNetCommands.IsSolution("Shop.SLN"));
        Assert.False(DotNetCommands.IsSolution(app));
        Assert.False(DotNetCommands.IsSolution(null));
    }

    [Fact]
    public void AReferenceThatWouldCloseACircleIsRefusedWithTheProjectsInBetween()
    {
        string P(string name) => Path.Combine(Path.GetTempPath(), "Shop", name, name + ".csproj");
        var graph = new ProjectReferenceGraph(new Dictionary<string, IEnumerable<string>>
        {
            [P("App")] = [P("ViewModels")],
            [P("ViewModels")] = [P("Core")],
            [P("Core")] = [],
            [P("Tests")] = [P("App")],
        });

        Assert.Null(graph.CycleReason(P("App"), P("Core")));
        Assert.Null(graph.CycleReason(P("Tests"), P("Core")));
        Assert.Equal("A project cannot reference itself.", graph.CycleReason(P("Core"), P("Core")));
        Assert.Equal("ViewModels already references Core.", graph.CycleReason(P("Core"), P("ViewModels")));
        Assert.Equal("App already depends on Core, through ViewModels.", graph.CycleReason(P("Core"), P("App")));
        Assert.Equal("Tests already depends on Core, through App, then ViewModels.", graph.CycleReason(P("Core"), P("Tests")));
        Assert.Equal([P("ViewModels")], graph.ReferencesOf(P("App")));
    }
}
