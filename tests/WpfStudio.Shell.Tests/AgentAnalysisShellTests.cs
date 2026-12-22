using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Testing;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The affected tests, code insight and project insight tools reach the IDE through <see cref="AnalysisMcpHost"/>. These run that path
/// against the real shell, so that what an agent reads is what the user's own views read.
/// </summary>
public sealed class AgentAnalysisShellTests
{
    private StudioMcpHost? _studio;

    private ShellTestContext Context() => new(configure: services =>
        services.AddSingleton(sp => _studio = new StudioMcpHost(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<IOptions<StudioPaths>>())));

    private AnalysisMcpHost Host(ShellTestContext context) => new(context.Dispatcher, _studio!);

    [Fact]
    public async Task BeforeTheShellExistsTheToolsSayTheIdeIsStillStarting()
    {
        var studio = new StudioMcpHost(new InlineDispatcher(), Options.Create(new StudioPaths { DataDirectory = Path.GetTempPath() }));
        IProjectInsightHost host = new AnalysisMcpHost(new InlineDispatcher(), studio);
        Assert.Contains("still starting", (await Assert.ThrowsAsync<InvalidOperationException>(() => host.GetBuildTimingAsync(default))).Message);
        var catalog = new StudioTestCatalog([new("Shop.Tests.csproj", "OrderTests", "Totals", null, null, StudioTestOutcome.NotRun, [])], false, "1 test");
        Assert.Same(catalog, AnalysisMcpHost.WithTraits(catalog, studio.AttachedShell));
    }

    [Fact]
    public async Task WithoutAWorkspaceTheProjectToolsSaySoAndTheGraphIsEmpty()
    {
        await using var context = Context();
        IProjectInsightHost projects = Host(context);
        ITestImpactHost impact = Host(context);
        Assert.Empty(await projects.GetProjectGraphAsync(default));
        Assert.Contains("No solution or folder is open", (await Assert.ThrowsAsync<InvalidOperationException>(() => projects.GetBuildTimingAsync(default))).Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => impact.GetAffectedTestsAsync(null, default));
    }

    [Fact]
    public async Task ProjectPropertiesAreReadFromDiskAndLaunchProfilesByNameOnly()
    {
        await using var context = Context();
        IProjectInsightHost projects = Host(context);
        string project = await context.CreateFileAsync("Shop.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0-windows</TargetFramework>\n    <UseWPF>true</UseWPF>\n  </PropertyGroup>\n</Project>\n");
        Directory.CreateDirectory(Path.Combine(context.Root, "Properties"));
        await File.WriteAllTextAsync(Path.Combine(context.Root, "Properties", "launchSettings.json"),
            "{ \"profiles\": { \"Shop\": { \"commandName\": \"Project\", \"environmentVariables\": { \"SHOP_MODE\": \"demo\" } } } }");

        var read = await projects.GetProjectPropertiesAsync(project, default);
        Assert.True(read.SdkStyle);
        Assert.Equal(["Shop"], read.LaunchProfiles);
        Assert.Contains(read.Properties, property => property.Value == "net10.0-windows" && property.Source == "project");
        Assert.DoesNotContain(read.Properties, property => property.Value == "demo");

        Assert.Contains("no longer on disk", (await Assert.ThrowsAsync<InvalidOperationException>(() => projects.GetProjectPropertiesAsync(Path.Combine(context.Root, "Gone.csproj"), default))).Message);
    }

    [Fact]
    public void TraitKeysTellTestsApartByProjectClassAndMethod()
    {
        Assert.NotEqual(TestsViewModel.TraitKey("A.csproj", "OrderTests", "Totals"), TestsViewModel.TraitKey("B.csproj", "OrderTests", "Totals"));
        Assert.NotEqual(TestsViewModel.TraitKey("A.csproj", "OrderTests", "Totals"), TestsViewModel.TraitKey("A.csproj", "OrderTests", "Taxes"));
        Assert.Equal(TestsViewModel.TraitKey("A.csproj", "OrderTests", "Totals"), TestsViewModel.TraitKey("A.csproj", "OrderTests", "Totals"));
    }
}

/// <summary>tests_affected against a real language worker, with a test project the way the Tests pane's own tests build one.</summary>
[Collection(TestRunCollection.Name)]
public sealed class AgentAffectedTestsShellTests
{
    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
            <PackageReference Include="xunit" Version="2.9.3" />
            <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
          </ItemGroup>
        </Project>
        """;

    private const string Tests = "using Xunit;\nnamespace Shop.Tests;\npublic class CartTests\n{\n    [Fact] public void Counts() { }\n}\n";

    [Fact]
    public Task ATestTypedAMomentAgoIsAffectedBeforeTheEditorHandsItsTextOver() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        string project = await test.CreateFileAsync(@"Shop\Shop.Tests.csproj", Project);
        string file = await test.CreateFileAsync(@"Shop\CartTests.cs", Tests);
        Assert.Equal(0, (await new WpfStudio.Workspace.BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await shell.LoadWorkspaceAsync(project);
        shell.Tests.IsShown = true;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
            while (shell.Tests.Projects.Count == 0) await Task.Delay(20, timeout.Token);

        // Typed, not saved, and asked about at once: well inside the pause after which the editor would pass the text on by itself.
        await shell.OpenDocumentAsync(file);
        shell.ActiveDocument!.State.Content = Tests.Replace("    [Fact] public void Counts() { }\n", "    [Fact] public void Counts() { }\n    [Fact] public void Fresh() { }\n", StringComparison.Ordinal);
        var affected = await ((IAgentAnalysisShell)shell).AffectedTestsForAgentAsync(StudioAffectedBaseline.LastTestRun, default);

        Assert.Contains(file, affected.ChangedFiles, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(affected.Tests, choice => choice.Method == "Fresh");
    });
}
