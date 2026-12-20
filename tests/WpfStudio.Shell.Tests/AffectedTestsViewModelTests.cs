using WpfStudio.App.Features.Testing;
using WpfStudio.Contracts;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Shell.Tests;

/// <summary>Run affected tests and the grouped list in the shell, against a real xUnit project and the library it tests.</summary>
[Collection(TestRunCollection.Name)]
public sealed class AffectedTestsViewModelTests
{
    private const string Library = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
        </Project>
        """;

    private const string Cart = "namespace Shop;\npublic class Cart { public int Count => 0; }\n";

    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
            <PackageReference Include="xunit" Version="2.9.3" />
            <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
            <ProjectReference Include="..\Lib\Lib.csproj" />
          </ItemGroup>
        </Project>
        """;

    private const string Tests = """
        using Xunit;
        namespace Shop.Tests;
        public class CartTests
        {
            [Fact] public void Counts() => Assert.Equal(0, new Cart().Count);
            [Fact] public void Adds() { }
        }
        public class OtherTests { [Fact, Trait("Category", "Slow")] public void Waits() { } }
        """;

    [Fact]
    public Task OnlyTheTestsThatUseAChangedTypeRun() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        string cart = await test.CreateFileAsync(@"Lib\Cart.cs", Cart);
        await test.CreateFileAsync(@"Lib\Lib.csproj", Library);
        string project = await test.CreateFileAsync(@"Shop\Shop.Tests.csproj", Project);
        await test.CreateFileAsync(@"Shop\CartTests.cs", Tests);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await shell.LoadWorkspaceAsync(project);
        tests.IsShown = true;
        await WaitForAsync(() => tests.Projects.Count > 0);
        Assert.Equal("Category: Slow", Row("Waits").TraitText);
        Assert.Equal([TestsViewModel.AnyTrait, "Category: Slow"], tests.TraitChoices);

        // Outside a repository nothing is known to have changed before the tests first ran.
        await tests.RunAffectedCommand.ExecuteAsync(null);
        Assert.StartsWith("No change is known yet.", shell.Status, StringComparison.Ordinal);
        Assert.Equal("3 not run", tests.Status);

        await shell.TestCommand.ExecuteAsync(null);
        Assert.Equal("3 tests passed", shell.Status);
        await tests.RunAffectedCommand.ExecuteAsync(null);
        Assert.Equal("Nothing changed since the tests last ran, so no test is affected", shell.Status);

        // An unsaved change to the library is saved, and only the test that uses what it declares runs.
        var adds = Row("Adds").Result;
        var waits = Row("Waits").Result;
        await shell.OpenDocumentAsync(cart);
        shell.ActiveDocument!.State.Content = Cart.Replace("=> 0", "=> 1", StringComparison.Ordinal);
        await tests.RunAffectedCommand.ExecuteAsync(null);
        Assert.Equal("1 test in 1 project affected by 1 changed file", tests.AffectedSummary);
        Assert.Equal("The test failed", shell.Status);
        Assert.Equal(TestOutcome.Failed, Row("Counts").Outcome);
        Assert.Same(adds, Row("Adds").Result);
        Assert.Same(waits, Row("Waits").Result);
        // That run tested the change.
        await tests.RunAffectedCommand.ExecuteAsync(null);
        Assert.Equal("Nothing changed since the tests last ran, so no test is affected", shell.Status);

        // Grouped by trait or by outcome, and narrowed to a trait.
        tests.GroupBy = TestGrouping.Trait;
        Assert.Equal(["Category: Slow", "No traits"], tests.Projects.Select(row => row.Name));
        Assert.Equal(("Waits", "OtherTests"), (tests.Projects[0].Children[0].Name, tests.Projects[0].Children[0].Context));
        tests.GroupBy = TestGrouping.Outcome;
        Assert.Equal(["Failed", "Passed"], tests.Projects.Select(row => row.Name));
        Assert.Equal("1 failed", tests.Projects[0].Summary);
        tests.SelectedTrait = "Category: Slow";
        Assert.Equal(["Passed"], tests.Projects.Select(row => row.Name));
        tests.ClearFilterCommand.Execute(null);
        tests.GroupBy = TestGrouping.Project;
        Assert.Equal(("Shop.Tests", ""), (Assert.Single(tests.Projects).Name, Row("Waits").Context));

        TestNode Row(string name) => tests.Projects.SelectMany(row => row.Methods()).Single(row => row.Name == name);
    });

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }
}
