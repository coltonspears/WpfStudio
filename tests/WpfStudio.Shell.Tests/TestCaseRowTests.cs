using WpfStudio.Contracts;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Testing;

namespace WpfStudio.Shell.Tests;

/// <summary>One case of a parameterized test, run on its own with the run setup's variables, against a real xUnit project.</summary>
[Collection(TestRunCollection.Name)]
public sealed class TestCaseRowTests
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

    // The second case passes only when the run setup gives the test process the variable.
    private const string Cart = """
        using Xunit;
        namespace Shop;
        public class CartTests
        {
            [Theory, InlineData(1), InlineData(2)]
            public void Many(int n) => Assert.True(n == 1 || System.Environment.GetEnvironmentVariable("SHOP_PROBE")?.Length == 16);
        }
        """;

    // Built from parts so that it is plainly not a real credential.
    private static string Value() => string.Concat("probe", "-value-", "4711");

    [Fact]
    public Task OneCaseRunsAloneWithTheVariablesOfTheRunSetup() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        var tests = shell.Tests;
        string project = await test.CreateFileAsync(@"Shop\Shop.Tests.csproj", Project);
        await test.CreateFileAsync(@"Shop\CartTests.cs", Cart);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await shell.LoadWorkspaceAsync(project);

        await shell.TestCommand.ExecuteAsync(null);
        var many = tests.Projects.SelectMany(row => row.Methods()).Single(row => row.Name == "Many");
        Assert.Equal([("(n: 1)", TestOutcome.Passed), ("(n: 2)", TestOutcome.Failed)], many.Children.Select(row => (row.Name, row.Outcome)));
        Assert.False(tests.HasRunSetup);

        tests.RunSetup.AddVariableCommand.Execute(null);
        tests.RunSetup.Variables[0].Name = "SHOP_PROBE";
        tests.RunSetup.Variables[0].Value = Value();
        Assert.True(tests.HasRunSetup);
        Assert.Contains("SHOP_PROBE", tests.RunSetupSummary, StringComparison.Ordinal);

        var first = many.Children[0].Result;
        tests.SelectedRow = many.Children[1];
        Assert.True(tests.IsCaseSelected);
        await tests.RunCaseCommand.ExecuteAsync(many.Children[1]);

        // Only that case ran; the other keeps what it had.
        Assert.Equal(TestOutcome.Passed, many.Children[1].Outcome);
        Assert.Same(first, many.Children[0].Result);
        Assert.Contains("Environment: SHOP_PROBE (values not shown)", shell.Output, StringComparison.Ordinal);
        Assert.Contains("DisplayName=", shell.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(Value(), shell.Output, StringComparison.Ordinal);
    });
}
