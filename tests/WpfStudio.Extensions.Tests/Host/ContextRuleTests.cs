using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Contexts;
using WpfStudio.Extensions.Registration;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// UI contexts that extensions describe by rules.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class ContextRuleTests(UiThread ui)
{
    [Theory]
    [InlineData(@"HierSingleSelectionName:\.cs$", true)]
    [InlineData(@"HierSingleSelectionName:\.xaml$", false)]
    [InlineData("ActiveEditorContentType:CSharp", true)]
    [InlineData("ActiveEditorContentType:code", true)]
    [InlineData("ActiveEditorContentType:XAML", false)]
    [InlineData("ActiveProjectCapability:CSharp | VB", true)]
    [InlineData("ActiveProjectCapability:CSharp + Nothing", false)]
    [InlineData("SolutionHasProjectCapability:VB", false)]
    [InlineData("ActiveProjectBuildProperty:TargetFramework=^net10", true)]
    [InlineData("SolutionHasProjectBuildProperty:Nullable=disable", false)]
    [InlineData("UserSettingsStoreQuery:Sample\\On", false)]
    [InlineData("SomethingNew:1", false)]
    public Task TermIsAboutTheWindow(string term, bool holds) => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        await ((IIdeDocuments)host.Workspace).OpenAsync(host.Workspace.PathOf("App", "A.cs"));

        Assert.Equal(holds, host.Get<IRuleTerms>().Holds(term));
    });

    [Fact]
    public Task ContextFollowsItsRule() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs", "B.txt");
        var rule = new UiContextRule(Guid.NewGuid(), "C# file", "Code", new Dictionary<string, string> { ["Code"] = @"HierSingleSelectionName:\.cs$" }, DelayMilliseconds: 0);
        host.Get<IContextRules>().Add([rule]);
        var context = UIContext.FromUIContextGuid(rule.Id);
        Assert.False(context.IsActive);

        await ((IIdeDocuments)host.Workspace).OpenAsync(host.Workspace.PathOf("App", "A.cs"));
        Assert.True(context.IsActive);

        await ((IIdeDocuments)host.Workspace).OpenAsync(host.Workspace.PathOf("App", "B.txt"));
        Assert.False(context.IsActive);
    });
}
