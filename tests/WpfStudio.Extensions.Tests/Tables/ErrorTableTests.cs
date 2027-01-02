using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensions.Tests.Host;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Tables;

/// <summary>
/// The Error List, as sources of extensions fill it and as extensions read it.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class ErrorTableTests(UiThread ui)
{
    [Fact]
    public Task RowsOfASourceAreProblems() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var source = new SpellingSource();
        var table = TableOf(host, StandardTables.ErrorsTable);

        Assert.True(table.AddSource(source, StandardTableKeyNames.Text, StandardTableKeyNames.Line));
        source.Show("teh", "recieve");
        await ShownAsync(host, 2);

        var problem = host.Get<IIdeProblems>().All[1];
        Assert.Equal(
            new IdeProblem(ProblemSeverity.Message, "Misspelled: recieve") { Code = "SP1", File = @"C:\Notes.txt", Line = 2, Column = 5, HelpLink = "https://example.com/sp1" },
            problem);
        Assert.False(table.AddSource(source));
        Assert.Equal([StandardTableKeyNames.Text, StandardTableKeyNames.Line], table.GetColumnsForSources([source]));

        source.Show("teh");
        await ShownAsync(host, 1);
        Assert.True(table.RemoveSource(source));
        await ShownAsync(host, 0);
        Assert.Empty(host.Troubles);
    });

    [Fact]
    public Task RowsForAnotherTableAreNotProblems() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var source = new SpellingSource();

        TableOf(host, StandardTables.TasksTable).AddSource(source);
        source.Show("teh");
        await Task.Delay(200);

        Assert.Empty(host.Get<IIdeProblems>().All);
        Assert.Same(source, Assert.Single(TableOf(host, StandardTables.TasksTable).Sources));
    });

    [Fact]
    public Task ExtensionsReadTheProblemsOfTheWindow() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Get<IIdeProblems>().Set("compiler", [new IdeProblem(ProblemSeverity.Error, "No such name") { Code = "CS0103", File = @"C:\A.cs", Line = 3, Column = 2 }]);

        var list = host.Service<SVsErrorList, IErrorList>();
        var row = Assert.Single(list.TableControl.Entries);

        Assert.True(row.TryGetValue(StandardTableKeyNames.ErrorSeverity, out __VSERRORCATEGORY severity));
        Assert.Equal(__VSERRORCATEGORY.EC_ERROR, severity);
        Assert.True(row.TryGetValue(StandardTableKeyNames.Line, out int line));
        Assert.Equal(2, line);
        Assert.True(row.TryGetValue(StandardTableKeyNames.ErrorCode, out string? code));
        Assert.Equal("CS0103", code);
    });

    private static ITableManager TableOf(RunningHost host, string name) =>
        host.Service<SComponentModel, IComponentModel>().GetService<ITableManagerProvider>().GetTableManager(name);

    private static async Task ShownAsync(RunningHost host, int count)
    {
        for (var attempt = 0; attempt < 100 && host.Get<IIdeProblems>().All.Count != count; attempt++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(count, host.Get<IIdeProblems>().All.Count);
    }
}
