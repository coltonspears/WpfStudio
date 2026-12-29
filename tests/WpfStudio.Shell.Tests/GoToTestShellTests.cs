using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

public sealed class GoToTestShellTests
{
    private const string Prices = "namespace Shop;\npublic class Prices\n{\n    public int Round() => 1;\n}\n";

    [Fact]
    public async Task ATypeAndItsTestsLeadToEachOther()
    {
        await using var test = new ShellTestContext();
        var prices = await test.CreateFileAsync("Prices.cs", Prices);
        var tests = await test.CreateFileAsync("PricesTests.cs", "public class PricesTests\n{\n}\n");
        var other = await test.CreateFileAsync("PricesheetTests.cs", "public class PricesheetTests { }\n");
        ((IWorkspaceLifecycleHost)test.Shell).AllFiles = [other, prices, tests];

        await test.Shell.OpenDocumentAsync(prices);
        await test.Shell.GoToTestCommand.ExecuteAsync(null);
        Assert.Equal(tests, test.Shell.ActiveDocument!.State.Path);

        await test.Shell.GoToTestCommand.ExecuteAsync(null);
        Assert.Equal(prices, test.Shell.ActiveDocument!.State.Path);
    }

    [Fact]
    public async Task ATypeWithoutTestsCanHaveAClassMadeForThem()
    {
        await using var test = new ShellTestContext();
        var prices = await test.CreateFileAsync(Path.Combine("Shop", "Prices.cs"), Prices);
        var shop = await test.CreateFileAsync(Path.Combine("Shop", "Shop.csproj"), "<Project />");
        var tests = await test.CreateFileAsync(Path.Combine("Shop.Tests", "Shop.Tests.csproj"), """<Project><ItemGroup><PackageReference Include="xunit" Version="2.9.3" /></ItemGroup></Project>""");
        test.Shell.Projects.Add(new("Shop", "Shop", shop, "net10.0", null, false, [new WorkspaceFile(prices, "Prices.cs", "Compile")]));
        test.Shell.Projects.Add(new("Shop.Tests", "Shop.Tests", tests, "net10.0", null, false, [], Dependencies: [new ProjectDependency("Project", "Shop", null, shop)]));
        await test.Shell.OpenDocumentAsync(prices);
        test.Shell.ActiveDocument!.State.CaretOffset = Prices.IndexOf("Round", StringComparison.Ordinal);

        var going = test.Shell.GoToTestCommand.ExecuteAsync(null);
        for (int wait = 0; wait < 500 && !test.Shell.IsPreviewOpen && !going.IsCompleted; wait++) await Task.Delay(20);
        Assert.True(test.Shell.IsPreviewOpen, test.Shell.Status);
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await going;

        var made = test.Store.Find(Path.Combine(test.Root, "Shop.Tests", "PricesTests.cs"));
        Assert.NotNull(made);
        Assert.Contains("public void Round()", made.Content);
        Assert.Contains("namespace Shop.Tests;", made.Content);
    }

    [Fact]
    public async Task WithoutATestProjectItSaysSo()
    {
        await using var test = new ShellTestContext();
        var prices = await test.CreateFileAsync("Prices.cs", Prices);
        await test.Shell.OpenDocumentAsync(prices);

        await test.Shell.GoToTestCommand.ExecuteAsync(null);

        Assert.Equal("No class with tests of Prices was found", test.Shell.Status);
        Assert.False(test.Shell.IsPreviewOpen);
    }
}
