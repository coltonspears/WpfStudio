using WpfStudio.Contracts;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>A type or member is deleted only when nothing in C# or XAML uses it.</summary>
public sealed class SafeDeleteShellTests
{
    private const string Model = """
        namespace App;

        public class Order
        {
            public int Total { get; set; }

            /// <summary>Only its own code calls it.</summary>
            public int Count(int depth) => depth == 0 ? 0 : Count(depth - 1);

            public void Add() => Total++;
        }

        """;

    [Fact]
    public async Task OnlyWhatNothingUsesIsDeleted()
    {
        await using var test = new ShellTestContext();
        var project = await test.CreateFileAsync("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        var path = await test.CreateFileAsync("App/Order.cs", Model);
        Assert.Equal(0, (await new BuildService().RunAsync(new BuildRequest(project, BuildOperation.Restore))).ExitCode);
        await test.Workspace.LoadAsync(new LoadWorkspaceRequest(project));
        await test.Shell.OpenDocumentAsync(path);
        var document = test.Shell.ActiveDocument!;

        // It is used by Add, and that is said instead.
        document.State.CaretOffset = Model.IndexOf("Total {", StringComparison.Ordinal);
        await test.Shell.SafeDeleteCommand.ExecuteAsync(null);
        Assert.Equal("Total was not deleted: 1 place still uses it", test.Shell.Status);
        Assert.Equal(10, Assert.Single(test.Shell.SearchResults).Line);
        Assert.Equal(Model, document.State.Content);

        // A local or parameter is not something to delete this way.
        document.State.CaretOffset = Model.IndexOf("depth", StringComparison.Ordinal);
        await test.Shell.SafeDeleteCommand.ExecuteAsync(null);
        Assert.Contains("not a declaration that can be removed", test.Shell.Status, StringComparison.Ordinal);

        document.State.CaretOffset = Model.IndexOf("Count(", StringComparison.Ordinal);
        var deleting = test.Shell.SafeDeleteCommand.ExecuteAsync(null);
        for (var waited = 0; !test.Shell.ChangeReview.IsOpen && !deleting.IsCompleted && waited < 600; waited++) await Task.Delay(50);
        Assert.True(test.Shell.ChangeReview.IsOpen, test.Shell.Status);
        test.Shell.ChangeReview.AcceptCommand.Execute(null);
        await deleting.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("Deleted Count, which nothing used", test.Shell.Status);
        Assert.DoesNotContain("Count", document.State.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("summary", document.State.Content, StringComparison.Ordinal);
        Assert.Contains("public void Add()", document.State.Content, StringComparison.Ordinal);
        Assert.Empty(test.Dialogs.Errors);
    }
}
