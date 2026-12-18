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
