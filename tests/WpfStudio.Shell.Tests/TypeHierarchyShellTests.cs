using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

public sealed class TypeHierarchyShellTests
{
    private const string Shapes = "namespace Demo;\npublic interface IShape { double Area(); }\npublic abstract class Shape : IShape { public abstract double Area(); }\n"
        + "public class Square : Shape { public override double Area() => 4; }\npublic sealed class Cube : Square { }\n";

    [Fact]
    public async Task TheHierarchyIsShownInSearchFilteredOpenedAndAskedAgainAndGoToBaseJumpsToTheOverriddenMember()
    {
        await using var test = new ShellTestContext();
        string project = await test.CreateFileAsync("Fixture.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        string source = Path.GetFullPath(await test.CreateFileAsync("Shapes.cs", Shapes));
        Assert.Equal(0, (await new BuildService().RunAsync(new BuildRequest(project, BuildOperation.Restore))).ExitCode);
        await test.Workspace.LoadAsync(new LoadWorkspaceRequest(project));
        await test.Shell.OpenDocumentAsync(source);
        var editor = test.Shell.ActiveDocument!;
        var text = editor.State.Content;
        editor.State.CaretOffset = text.IndexOf("class Square", StringComparison.Ordinal) + "class Sq".Length;

        await test.Shell.ShowTypeHierarchyCommand.ExecuteAsync(null);

        var hierarchy = test.Shell.TypeHierarchy;
        Assert.NotNull(hierarchy);
        Assert.Equal(["IShape", "object", "Shape", "Square", "Cube"], hierarchy.Rows.Select(row => row.Name).ToArray());
        Assert.True(hierarchy.Rows[3].IsStart);
        Assert.True(hierarchy.Rows[1].IsMetadata);
        Assert.False(hierarchy.Rows[2].IsMetadata);
        Assert.Equal("overrides Area", hierarchy.Rows[2].Members);
        Assert.Equal("implements Area", hierarchy.Rows[0].Members);
        Assert.Equal("5 types", hierarchy.CountText);
        Assert.StartsWith("Type hierarchy of Square", test.Shell.SearchResultsTitle, StringComparison.Ordinal);
        Assert.Empty(test.Shell.SearchResults);

        // The filter keeps the match and the rows above it.
        hierarchy.Filter = "cube";
        Assert.Equal(["object", "Shape", "Square", "Cube"], hierarchy.Rows.Select(row => row.Name).ToArray());
        Assert.Equal("4 of 5 types", hierarchy.CountText);
        hierarchy.Filter = "";
        Assert.Equal(5, hierarchy.Rows.Count);

        // A framework row has nothing to open; a source row opens its declaration.
        await hierarchy.OpenCommand.ExecuteAsync(hierarchy.Rows[1]);
        Assert.Contains("no source in this workspace", test.Shell.Status, StringComparison.Ordinal);
        await hierarchy.OpenCommand.ExecuteAsync(hierarchy.Rows[2]);
        Assert.Equal(source, Path.GetFullPath(test.Shell.ActiveDocument!.State.Path));
        Assert.Equal(text.IndexOf("class Shape", StringComparison.Ordinal) + "class ".Length, test.Shell.ActiveDocument.State.CaretOffset);

        // A row's own hierarchy replaces the list.
        await hierarchy.ShowHierarchyOfCommand.ExecuteAsync(hierarchy.Rows[2]);
        Assert.NotSame(hierarchy, test.Shell.TypeHierarchy);
        Assert.Equal("Shape", test.Shell.TypeHierarchy!.Rows.Single(row => row.IsStart).Name);

        // Go to base from an override lands on the member it overrides.
        editor.State.CaretOffset = text.IndexOf("Area() => 4", StringComparison.Ordinal) + 2;
        await test.Shell.GoToBaseCommand.ExecuteAsync(null);
        Assert.Equal(text.IndexOf("abstract double Area", StringComparison.Ordinal) + "abstract double ".Length, test.Shell.ActiveDocument!.State.CaretOffset);
        // From the abstract member, the interface member it implements.
        await test.Shell.GoToBaseCommand.ExecuteAsync(null);
        Assert.Equal(text.IndexOf("double Area();", StringComparison.Ordinal) + "double ".Length, test.Shell.ActiveDocument!.State.CaretOffset);
        // From a type without a source base: says so and stays.
        editor.State.CaretOffset = text.IndexOf("interface IShape", StringComparison.Ordinal) + "interface I".Length;
        await test.Shell.GoToBaseCommand.ExecuteAsync(null);
        Assert.Contains("does not extend", test.Shell.Status, StringComparison.Ordinal);

        // Another list in Search puts the hierarchy away.
        Assert.NotNull(test.Shell.TypeHierarchy);
        await test.Shell.GoToImplementationCommand.ExecuteAsync(null);
        Assert.NotEmpty(test.Shell.SearchResults);
        Assert.Null(test.Shell.TypeHierarchy);
    }
}
