using System.Collections.Concurrent;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Surround with in the editor and the shell, and the library that reads snippets of your own.</summary>
public sealed class SnippetSurroundTests
{
    [Fact]
    public Task SurroundReindentsTheSelectedLinesAsOneUndoableEditWithTheFirstFieldSelected() => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        const string source = "class C\n{\n    void M()\n    {\n        Call();\n            Next();\n    }\n}";
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Surround.cs"), source);
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        var editor = new EditorSurface { ViewModel = model };
        var start = source.IndexOf("Call", StringComparison.Ordinal);
        editor.Select(start, source.IndexOf("Next", StringComparison.Ordinal) - start);
        model.InsertSnippet(SnippetSurround.CSharp.Single(template => template.Shortcut == "if"));
        var unit = editor.Options.IndentationString;
        Assert.Equal("class C\n{\n    void M()\n    {\n        if (true)\n        {\n        " + unit + "Call();\n        " + unit + "    Next();\n        }\n    }\n}", state.Content);
        Assert.Equal("true", editor.SelectedText);
        editor.Undo();
        Assert.Equal(source, state.Content);
    });

    [Fact]
    public Task SurroundKeepsCrlfAndMirrorsFollowTheField() => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        const string source = "{\r\n    Work();\r\n}";
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Loop.cs"), source);
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        var editor = new EditorSurface { ViewModel = model };
        var start = source.IndexOf("Work", StringComparison.Ordinal);
        editor.Select(start, 2);
        model.InsertSnippet(SnippetSurround.CSharp.Single(template => template.Shortcut == "for"));
        var unit = editor.Options.IndentationString;
        Assert.Equal("{\r\n    for (var i = 0; i < length; i++)\r\n    {\r\n    " + unit + "Work();\r\n    }\r\n}", state.Content);
        Assert.Equal("i", editor.SelectedText);
        editor.SelectedText = "index";
        Assert.Contains("for (var index = 0; index < length; index++)", state.Content, StringComparison.Ordinal);
    });

    [Fact]
    public Task AXamlSnippetOfYourOwnWrapsSelectedElements() => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        const string source = "<StackPanel>\n    <TextBlock />\n    <Button />\n</StackPanel>";
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Card.xaml"), source);
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        var editor = new EditorSurface { ViewModel = model };
        var start = source.IndexOf("<TextBlock", StringComparison.Ordinal);
        editor.Select(start, source.IndexOf("</StackPanel>", StringComparison.Ordinal) - start);
        var card = new CodeSnippet("", "Card", ".xaml", "<Border Padding=\"$padding=8$\">\n    $selected$$end$\n</Border>") { Source = SnippetSource.Repository, IsExpansion = false, IsSurround = true };
        model.InsertSnippet(card);
        var unit = editor.Options.IndentationString;
        Assert.Equal("<StackPanel>\n    <Border Padding=\"8\">\n    " + unit + "<TextBlock />\n    " + unit + "<Button />\n    </Border>\n</StackPanel>", state.Content);
        Assert.Equal("8", editor.SelectedText);
    });

    [Fact]
    public async Task SurroundWithListsTheCSharpWrappersAndTakesTheCaretLine()
    {
        await using var test = new ShellTestContext();
        const string content = "class C\n{\n    void M()\n    {\n        Call();\n    }\n}";
        var path = await test.CreateFileAsync("Sample.cs", content);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        await test.Shell.SurroundWithCommand.ExecuteAsync(null);
        Assert.True(test.Shell.Palette.IsOpen);
        var labels = test.Shell.Palette.Results.Select(entry => entry.Label).ToArray();
        Assert.Contains("Surround with: if", labels);
        Assert.Contains("Surround with: try … catch", labels);
        Assert.Contains("Surround with: #region", labels);
        Assert.DoesNotContain(labels, label => label.StartsWith("Snippet: ", StringComparison.Ordinal));

        // No editor view is attached here: the request the view would act on is what is checked.
        CodeSnippet? requested = null;
        editor.SnippetRequested += snippet => requested = snippet;
        editor.Navigate(content.IndexOf("Call", StringComparison.Ordinal));
        await test.Shell.Palette.Results.First(entry => entry.Label == "Surround with: lock").Execute();
        Assert.Equal("lock", requested?.Shortcut);
        Assert.Equal("        Call();", editor.SelectedText);
    }

    [Fact]
    public async Task SurroundWithExplainsWhatXamlItCanWrap()
    {
        await using var test = new ShellTestContext();
        var path = await test.CreateFileAsync("View.xaml", "<Grid />");
        await test.Shell.OpenDocumentAsync(path);
        await test.Shell.SurroundWithCommand.ExecuteAsync(null);
        Assert.False(test.Shell.Palette.IsOpen);
        // Without a solution the language service may not run; either way the status says what Surround with needs.
        Assert.Contains("XAML", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLibraryReadsBothFoldersAndReadsAgainWhenAFileArrives()
    {
        var root = Path.Combine(Path.GetTempPath(), "WpfStudio-Snippets-" + Guid.NewGuid().ToString("N"));
        var previous = SnippetCatalog.User;
        try
        {
            var data = Path.Combine(root, "data");
            var workspace = Path.Combine(root, "my repo");
            var shared = Path.Combine(workspace, ".wpfstudio", "snippets");
            Directory.CreateDirectory(shared);
            Directory.CreateDirectory(Path.Combine(data, "snippets"));
            await File.WriteAllTextAsync(Path.Combine(shared, "team.json"), """[{ "shortcut": "zzteam", "language": "csharp", "body": "team$end$" }]""");
            await File.WriteAllTextAsync(Path.Combine(data, "snippets", "mine.json"), """[{ "shortcut": "zzmine", "language": "csharp", "body": "mine$end$" }]""");
            var bad = Path.Combine(data, "snippets", "bad.snippet");
            await File.WriteAllTextAsync(bad, "<CodeSnippets>");
            var reports = new ConcurrentQueue<string>();
            using var library = new UserSnippetLibrary(data, () => workspace, new InlineDispatcher(), reports.Enqueue);
            Assert.False(library.IsStarted);
            var load = await library.ReloadAsync();
            Assert.True(library.IsStarted);
            Assert.Equal(["zzteam", "zzmine"], load!.Snippets.Select(snippet => snippet.Shortcut));
            Assert.Equal(SnippetSource.Repository, load.Snippets[0].Source);
            Assert.StartsWith("Snippets: skipped " + bad + ": not valid XML", Assert.Single(reports), StringComparison.Ordinal);
            // The next read does not report the same file again.
            await library.ReloadAsync();
            Assert.Single(reports);

            // A file added to a watched folder is read after a short pause, without asking.
            var later = Path.Combine(shared, "later.snippet");
            await File.WriteAllTextAsync(later, "<NotASnippet />");
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            while (!reports.Any(line => line.Contains(later, StringComparison.Ordinal)) && DateTime.UtcNow < deadline) await Task.Delay(50);
            Assert.Contains(reports, line => line.StartsWith("Snippets: skipped " + later + ": not a Visual Studio snippet file", StringComparison.Ordinal));
            Assert.Single(reports, line => line.Contains(bad, StringComparison.Ordinal));
        }
        finally
        {
            SnippetCatalog.User = previous;
            Directory.Delete(root, recursive: true);
        }
    }

    private static Task OnDispatcherAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await action();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
