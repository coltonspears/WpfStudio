using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Extensions.Contributed;
using WpfStudio.App.Features.Extensions.Ide;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// What extensions are told about the window, and what they do to it.
/// </summary>
public sealed class ExtensionIdeTests
{
    [Fact]
    public async Task DocumentTellsWhatHappensToIt()
    {
        await using var context = new ShellTestContext();
        var messenger = context.Services.GetRequiredService<IMessenger>();
        var documents = new IdeDocuments(context.Shell, messenger);
        var changes = new List<DocumentChange>();
        messenger.Register<DocumentChangedMessage>(this, (_, message) => changes.Add(message.Change));
        var path = await context.CreateFileAsync("A.cs", "class A { }\r\n");

        var document = await documents.OpenAsync(path);
        Assert.NotNull(document);
        document.Edit([new DocumentEdit(6, 1, "Other"), new DocumentEdit(0, 0, "public ")]);
        document.Select(13, 5);
        Assert.True(await documents.SaveAsync(document));
        Assert.True(await documents.CloseAsync(document, UnsavedText.Save));

        Assert.Equal([DocumentChange.Opened, DocumentChange.Activated, DocumentChange.Edited, DocumentChange.Saving, DocumentChange.Saved, DocumentChange.Closed], changes);
        Assert.Equal("public class Other { }\r\n", await File.ReadAllTextAsync(path));
        Assert.Equal((13, 5), (document.SelectionStart, document.SelectionLength));
    }

    [Fact]
    public async Task ProgressGoesWhenTheJobIsDoneUnlessSomethingNewerIsThere()
    {
        await using var context = new ShellTestContext();
        var waiting = new Queue<Action>();
        var status = new IdeStatus(context.Shell, new LateDispatcher(waiting));

        using (var progress = status.Begin("Working"))
        {
            progress.Report("Working", 0.5);
        }

        RunAll(waiting);
        Assert.Equal("Ready", context.Shell.Status);

        using (status.Begin("Working again"))
        {
            status.Text = "Saved";
        }

        RunAll(waiting);
        Assert.Equal("Saved", context.Shell.Status);
    }

    [Fact]
    public async Task SameDocumentIsAlwaysTheSameObject()
    {
        await using var context = new ShellTestContext();
        var documents = new IdeDocuments(context.Shell, context.Services.GetRequiredService<IMessenger>());
        var path = await context.CreateFileAsync("A.cs", "class A { }\r\n");

        var opened = await documents.OpenAsync(path);

        Assert.Same(opened, documents.Active);
        Assert.Same(opened, documents.Find(path.ToUpperInvariant()));
        Assert.Same(opened, Assert.Single(documents.Open));
        Assert.Null(await documents.OpenAsync(Path.Combine(context.Root, "Missing.cs")));
    }

    [Fact]
    public async Task ProblemsOfAnExtensionStandBesideTheOthers()
    {
        await using var context = new ShellTestContext();
        var messenger = context.Services.GetRequiredService<IMessenger>();
        var problems = new IdeProblems(context.Shell, context.Services.GetRequiredService<ExtensionProblems>(), messenger);

        problems.Set("one", [new IdeProblem(ProblemSeverity.Warning, "First") { File = @"C:\A.cs", Line = 3, Column = 2 }]);
        problems.Set("two", [new IdeProblem(ProblemSeverity.Error, "Second")]);
        problems.Set("one", [new IdeProblem(ProblemSeverity.Warning, "Third") { File = @"C:\A.cs", Line = 4, Column = 2 }]);

        Assert.Equal(["Second", "Third"], problems.All.Select(problem => problem.Text).Order());
        Assert.Equal(4, problems.All.Single(problem => problem.Text == "Third").Line);
    }

    [Fact]
    public async Task SolutionIsDescribedWhenItOpensAndCloses()
    {
        await using var context = new ShellTestContext();
        var messenger = context.Services.GetRequiredService<IMessenger>();
        var workspace = new IdeWorkspace(context.Shell, messenger);
        var changes = new List<SolutionChangedMessage>();
        messenger.Register<SolutionChangedMessage>(this, (_, message) => changes.Add(message));
        await context.CreateFileAsync("App/Views/Main.cs", "class Main { }");
        var project = await context.CreateFileAsync("App/Sample.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);

        await workspace.OpenAsync(project);
        var opened = Assert.Single(workspace.Solution?.Projects ?? []);
        await workspace.CloseAsync();

        Assert.Equal(("Sample", "net10.0", true, true), (opened.Name, opened.TargetFramework, opened.IsExecutable, opened.IsSdkStyle));
        Assert.Equal([Path.Combine("Views", "Main.cs")], opened.Files.Select(file => file.LogicalPath));
        Assert.Null(workspace.Solution);
        Assert.Null(changes.Last().After);
        Assert.All(changes.Zip(changes.Skip(1)), pair => Assert.Same(pair.First.After, pair.Second.Before));
    }

    private static void RunAll(Queue<Action> waiting)
    {
        while (waiting.TryDequeue(out var action))
        {
            action();
        }
    }

    // Runs nothing by itself, like a window that is busy.
    private sealed class LateDispatcher(Queue<Action> waiting) : IUiDispatcher
    {
        public void Post(Action action) => waiting.Enqueue(action);

        public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
        {
            waiting.Enqueue(action);

            return Task.CompletedTask;
        }
    }
}
