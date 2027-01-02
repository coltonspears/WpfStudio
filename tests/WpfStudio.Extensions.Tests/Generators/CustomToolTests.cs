using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensions.Host.Generators;
using WpfStudio.Extensions.Tests.Host;
using WpfStudio.Extensions.Tests.LanguageServers;

namespace WpfStudio.Extensions.Tests.Generators;

/// <summary>
/// Tools of extensions that make another file from a file.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class CustomToolTests(UiThread ui)
{
    private const string Tool = "WordGenerator";

    [Fact]
    public Task SavingAFileRunsItsTool() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var (source, made) = (host.Workspace.PathOf("App", "Notes.cs"), host.Workspace.PathOf("App", "Notes.Words.cs"));
        await host.CustomTools.SetAsync(host.Workspace.PathOf("App", "App.csproj"), source, Tool);
        var document = Assert.IsAssignableFrom<IIdeDocument>(await host.Get<IIdeDocuments>().OpenAsync(source));

        await host.Get<IIdeDocuments>().SaveAsync(document);

        // The made file joins the project once it is written.
        await ServedFile.WaitAsync(() => host.CustomTools.Additions == 1);
        Assert.Equal($"namespace Own {{ class Words {{ const string From = \"Notes.cs\"; const int Length = {document.Text.Length}; }} }}", await File.ReadAllTextAsync(made));
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task SavingAFileAgainAtOnceWaitsForTheFirstResult() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var source = host.Workspace.PathOf("App", "Notes.cs");
        await host.CustomTools.SetAsync(host.Workspace.PathOf("App", "App.csproj"), source, Tool);

        var made = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => host.Get<ICustomTools>().RunAsync(source)));

        Assert.DoesNotContain(false, made);
        Assert.Equal(1, host.CustomTools.Additions);
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task ComplaintsOfAToolAreProblems() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        var source = host.Workspace.PathOf("App", "Notes.cs");
        await File.WriteAllTextAsync(source, "broken");

        var item = host.Service<SDTE, EnvDTE.DTE>().Solution.FindProjectItem(source);
        item.Properties.Item("CustomTool").Value = Tool;

        Assert.Equal(Tool, item.Properties.Item("CustomTool").Value);
        Assert.Equal(new IdeProblem(ProblemSeverity.Error, "This is broken.") { Code = Tool, File = source, Line = 3, Column = 5 }, Assert.Single(host.Get<IIdeProblems>().All));
        Assert.False(File.Exists(host.Workspace.PathOf("App", "Notes.Words.cs")));

        await File.WriteAllTextAsync(source, "fine");
        ((VSLangProj.VSProjectItem)item.Object).RunCustomTool();

        Assert.Empty(host.Get<IIdeProblems>().All);
        Assert.True(File.Exists(host.Workspace.PathOf("App", "Notes.Words.cs")));
    });

    [Fact]
    public Task MenuOfAFileOffersTheTools() => ui.RunAsync(async () =>
    {
        await using var host = await StartAsync();
        host.Workspace.SelectedPath = host.Workspace.PathOf("App", "Notes.cs");

        var choose = EntriesOf(host).Single(command => command.Title == Tool);
        Assert.False(choose.IsChecked);
        Assert.False(EntriesOf(host)[0].IsEnabled);
        await choose.RunAsync();

        Assert.True(EntriesOf(host).Single(command => command.Title == Tool).IsChecked);
        Assert.True(EntriesOf(host)[0].IsEnabled);
        Assert.True(File.Exists(host.Workspace.PathOf("App", "Notes.Words.cs")));
    });

    private static async Task<RunningHost> StartAsync()
    {
        var host = await RunningHost.StartAsync();
        await host.InstallAsync("Generator.vsix", SampleExtension.WriteGenerator);
        host.Workspace.Show("Notes.cs");

        return host;
    }

    private static IReadOnlyList<ContributedCommand> EntriesOf(RunningHost host) =>
    [
        .. host.Get<IContributionRegistry>()
            .MenuAt(MenuPlaces.FileContext)
            .OfType<SubmenuNode>()
            .Single(node => node.Menu.Title == "Custom tool")
            .Items
            .OfType<CommandNode>()
            .Select(node => node.Command)
    ];
}
