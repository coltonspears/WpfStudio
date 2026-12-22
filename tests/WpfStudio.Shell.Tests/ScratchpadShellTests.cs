using WpfStudio.Contracts;
using WpfStudio.Core.Scratchpad;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// C# scratchpads in the shell, with a stand-in runner and the test's own data folder: New, the open list, Run and Stop, where
/// the output and the first error go, Reference the current project and Add package.
/// </summary>
public sealed class ScratchpadShellTests
{
    private static string Folder(ShellTestContext test) => Path.Combine(test.Root, "state", "scratchpads");

    private static async Task<string> NewAsync(ShellTestContext test)
    {
        await test.Shell.Scratchpad.NewCommand.ExecuteAsync(null);
        return test.Shell.ActiveDocument!.State.Path;
    }

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Waited in vain for " + what + ".");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task NewCreatesTheNextScratchpadAndOpensItAsAnEditorTab()
    {
        await using var test = new ShellTestContext();
        var first = await NewAsync(test);
        var second = await NewAsync(test);

        Assert.Equal(Path.GetFullPath(Path.Combine(Folder(test), "Scratch 1.cs")), Path.GetFullPath(first));
        Assert.Equal(Path.GetFullPath(Path.Combine(Folder(test), "Scratch 2.cs")), Path.GetFullPath(second));
        Assert.Equal(2, test.Shell.Documents.Count);
        Assert.Contains("static void Dump(object? value, string? label = null)", test.Shell.ActiveDocument!.State.Content, StringComparison.Ordinal);
        Assert.False(test.Shell.ActiveDocument.State.IsDirty);
        Assert.True(test.Shell.Scratchpad.IsScratchpadActive);
    }

    [Fact]
    public async Task TheListShowsTheNewestFirstAndRenamesAndDeletes()
    {
        await using var test = new ShellTestContext();
        var scratchpad = test.Shell.Scratchpad;
        var older = await NewAsync(test);
        var newer = await NewAsync(test);
        File.SetLastWriteTime(older, DateTime.Now.AddDays(-2));
        File.WriteAllText(newer, "var answer = 42;\n");

        await scratchpad.OpenListCommand.ExecuteAsync(null);

        Assert.True(scratchpad.IsOverlayOpen);
        Assert.True(scratchpad.IsListOpen);
        Assert.Equal(["Scratch 2", "Scratch 1"], scratchpad.Items.Select(item => item.Name));
        Assert.Equal("var answer = 42;", scratchpad.Items[0].FirstLine);
        Assert.Equal("2 scratchpads", scratchpad.ListStatus);
        Assert.Same(scratchpad.Items[0], scratchpad.Selected);

        scratchpad.Query = "answer";
        Assert.Equal(["Scratch 2"], scratchpad.Items.Select(item => item.Name));
        scratchpad.Query = "";
        scratchpad.MoveSelectionCommand.Execute("1");
        Assert.Equal("Scratch 1", scratchpad.Selected!.Name);

        // Rename the open one: its tab follows the file.
        scratchpad.RenameCommand.Execute(null);
        Assert.True(scratchpad.IsRenaming);
        Assert.Equal("Scratch 1", scratchpad.RenameText);
        scratchpad.RenameText = "../Escape";
        Assert.Equal("A name cannot contain \\ / : * ? \" < > | or control characters.", scratchpad.RenameError);
        Assert.False(scratchpad.CommitRenameCommand.CanExecute(null));
        scratchpad.RenameText = "Scratch 2";
        await scratchpad.CommitRenameCommand.ExecuteAsync(null);
        Assert.Equal("A scratchpad called Scratch 2 already exists.", scratchpad.RenameError);
        scratchpad.RenameText = "Dates and times";
        await scratchpad.CommitRenameCommand.ExecuteAsync(null);

        var renamed = Path.Combine(Folder(test), "Dates and times.cs");
        Assert.False(scratchpad.IsRenaming);
        Assert.True(File.Exists(renamed));
        Assert.False(File.Exists(older));
        Assert.Equal("Dates and times", scratchpad.Selected!.Name);
        Assert.Contains(test.Shell.Documents, document => Path.GetFullPath(document.State.Path) == Path.GetFullPath(renamed));
        Assert.DoesNotContain(test.Shell.Documents, document => Path.GetFullPath(document.State.Path) == Path.GetFullPath(older));

        // Delete asks first; declining keeps the file.
        await scratchpad.DeleteCommand.ExecuteAsync(null);
        Assert.True(File.Exists(renamed));
        test.Dialogs.Confirmations.Enqueue(true);
        await scratchpad.DeleteCommand.ExecuteAsync(null);
        Assert.False(File.Exists(renamed));
        Assert.Equal(["Scratch 2"], scratchpad.Items.Select(item => item.Name));
        Assert.DoesNotContain(test.Shell.Documents, document => Path.GetFullPath(document.State.Path) == Path.GetFullPath(renamed));

        await scratchpad.OpenSelectedCommand.ExecuteAsync(null);
        Assert.False(scratchpad.IsOverlayOpen);
        Assert.Equal(Path.GetFullPath(newer), Path.GetFullPath(test.Shell.ActiveDocument!.State.Path));
    }

    [Fact]
    public async Task NewFromTheOpenListClosesItAndOpensTheNewTab()
    {
        await using var test = new ShellTestContext();
        var scratchpad = test.Shell.Scratchpad;
        await NewAsync(test);
        await scratchpad.OpenListCommand.ExecuteAsync(null);
        Assert.True(scratchpad.IsListOpen);

        var created = await NewAsync(test);

        Assert.False(scratchpad.IsOverlayOpen);
        Assert.Equal(Path.GetFullPath(Path.Combine(Folder(test), "Scratch 2.cs")), Path.GetFullPath(created));
        await scratchpad.OpenListCommand.ExecuteAsync(null);
        Assert.Equal(2, scratchpad.Items.Count);
    }

    [Fact]
    public async Task RunIsOnlyForAScratchpadAndSavesItFirst()
    {
        await using var test = new ShellTestContext();
        var runner = new FakeRunner();
        test.Shell.Scratchpad.Runner = runner;
        var other = await test.CreateFileAsync("Program.cs", "class Program { }\n");
        await test.Shell.OpenDocumentAsync(other);
        Assert.False(test.Shell.Scratchpad.RunCommand.CanExecute(null));

        var path = await NewAsync(test);
        Assert.True(test.Shell.Scratchpad.RunCommand.CanExecute(null));
        test.Shell.ActiveDocument!.State.Content = "Console.WriteLine(\"edited\");\n";
        Assert.True(test.Shell.ActiveDocument.State.IsDirty);

        await test.Shell.Scratchpad.RunCommand.ExecuteAsync(null);

        Assert.Equal(Path.GetFullPath(path), Path.GetFullPath(runner.RanFile!));
        Assert.Equal("Console.WriteLine(\"edited\");\n", runner.ContentWhenRun);
        Assert.False(test.Shell.ActiveDocument.State.IsDirty);

        await test.Shell.OpenDocumentAsync(other);
        Assert.False(test.Shell.Scratchpad.RunCommand.CanExecute(null));
    }

    [Fact]
    public async Task OutputGoesToTheOutputPaneAndTheFirstErrorIsSelected()
    {
        await using var test = new ShellTestContext();
        var path = await NewAsync(test);
        test.Shell.ActiveDocument!.State.Content = "var a = 1;\nConsole.WriteLine(a)\n";
        var shown = new List<string>();
        test.Shell.ToolRequested += shown.Add;
        test.Shell.Scratchpad.Runner = new FakeRunner
        {
            Lines = [path + "(2,21): error CS1002: ; expected", "", "The build failed. Fix the build errors and run again."],
            Result = new(1, false, true, TimeSpan.FromMilliseconds(800), null, [new(path, 2, 21, "error", "CS1002", "; expected")], []),
        };

        await test.Shell.Scratchpad.RunCommand.ExecuteAsync(null);

        Assert.Contains("Output", shown);
        Assert.Contains("Scratchpad: Scratch 1" + Environment.NewLine, test.Shell.Output, StringComparison.Ordinal);
        Assert.Contains("error CS1002: ; expected", test.Shell.Output, StringComparison.Ordinal);
        Assert.Contains("Scratchpad: Scratch 1 did not build · 1 error; first at line 2 · 800 ms", test.Shell.Output, StringComparison.Ordinal);
        Assert.Equal("1 error; first at line 2", test.Shell.Status);
        var editor = test.Shell.ActiveDocument;
        Assert.Equal("var a = 1;\n".Length + 20, editor.State.CaretOffset);
        Assert.False(test.Shell.Scratchpad.IsRunning);
    }

    [Fact]
    public async Task AnExceptionSelectsItsLineAndTheExitCodeAndTimesEndTheSection()
    {
        await using var test = new ShellTestContext();
        var path = await NewAsync(test);
        test.Shell.ActiveDocument!.State.Content = "Console.WriteLine(1);\nConsole.WriteLine(2);\nthrow new Exception();\n";
        test.Shell.Scratchpad.Runner = new FakeRunner
        {
            Lines = ["1", "2", "Unhandled exception. System.Exception: Exception of type 'System.Exception' was thrown.", "   at Program.<Main>$(String[] args) in " + path + ":line 3"],
            BuildTime = TimeSpan.FromSeconds(1.5),
            Result = new(134, false, false, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1.5), [], [new("Program.<Main>$(String[] args)", path, 3)]),
        };

        await test.Shell.Scratchpad.RunCommand.ExecuteAsync(null);

        Assert.Contains("1" + Environment.NewLine + "2" + Environment.NewLine + "Unhandled exception.", test.Shell.Output, StringComparison.Ordinal);
        Assert.Contains("Scratchpad: Scratch 1 ended · exit code 134 · build 1.5 s · run 500 ms", test.Shell.Output, StringComparison.Ordinal);
        Assert.Equal("Scratch 1 stopped with an exception at line 3 · exit code 134", test.Shell.Status);
        Assert.Equal("Console.WriteLine(1);\nConsole.WriteLine(2);\n".Length, test.Shell.ActiveDocument.State.CaretOffset);
    }

    [Fact]
    public async Task AnSdkThatCannotRunFilesSaysWhatToInstallAndRunsNothing()
    {
        await using var test = new ShellTestContext();
        await NewAsync(test);
        var runner = new FakeRunner { Sdk = new(false, "8.0.414", "Scratchpads need the .NET 10 SDK or later.") };
        test.Shell.Scratchpad.Runner = runner;

        await test.Shell.Scratchpad.RunCommand.ExecuteAsync(null);

        Assert.Null(runner.RanFile);
        Assert.Equal("Scratchpads need the .NET 10 SDK or later.", test.Shell.Status);
    }

    [Fact]
    public async Task StopCancelsTheRun()
    {
        await using var test = new ShellTestContext();
        await NewAsync(test);
        var runner = new FakeRunner { WaitForStop = true };
        test.Shell.Scratchpad.Runner = runner;
        Assert.False(test.Shell.Scratchpad.StopCommand.CanExecute(null));

        var run = test.Shell.Scratchpad.RunCommand.ExecuteAsync(null);
        await UntilAsync(() => runner.Started, "the run to start");
        Assert.True(test.Shell.Scratchpad.IsRunning);
        Assert.True(test.Shell.Scratchpad.StopCommand.CanExecute(null));
        Assert.False(test.Shell.Scratchpad.RunCommand.CanExecute(null));

        test.Shell.Scratchpad.StopCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(runner.WasCancelled);
        Assert.False(test.Shell.Scratchpad.IsRunning);
        Assert.Equal("Stopped Scratch 1", test.Shell.Status);
        Assert.Contains("Scratchpad: Scratch 1 stopped after", test.Shell.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReferenceTheCurrentProjectTogglesTheDirective()
    {
        await using var test = new ShellTestContext();
        var path = await NewAsync(test);
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "#:property PublishAot=false\n\nConsole.WriteLine();\n";
        await test.Shell.Scratchpad.ReferenceProjectCommand.ExecuteAsync(null);
        Assert.StartsWith("Open a solution", test.Shell.Status, StringComparison.Ordinal);

        var projectPath = Path.Combine(test.Root, "Shop App", "Shop App.csproj");
        var project = new WorkspaceProject("shop", "Shop App", projectPath, "net8.0-windows", null, true, []);
        test.Shell.Projects.Add(project);
        test.Shell.StartupProject = project;
        Assert.Same(project, test.Shell.CurrentProject);

        await test.Shell.Scratchpad.ReferenceProjectCommand.ExecuteAsync(null);

        var relative = Path.GetRelativePath(Path.GetDirectoryName(path)!, projectPath);
        Assert.Equal("#:property PublishAot=false\n#:project " + relative + "\n#:property TargetFramework=net8.0-windows\n\nConsole.WriteLine();\n", editor.State.Content);
        Assert.Equal("The scratchpad now references Shop App and builds for net8.0-windows, as it does", test.Shell.Status);

        await test.Shell.Scratchpad.ReferenceProjectCommand.ExecuteAsync(null);
        Assert.Equal("#:property PublishAot=false\n\nConsole.WriteLine();\n", editor.State.Content);
        Assert.Equal("Removed the reference to Shop App", test.Shell.Status);
    }

    [Fact]
    public async Task AddPackageOffersTheSourcesVersionsAndInsertsTheLine()
    {
        await using var test = new ShellTestContext();
        await NewAsync(test);
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "#:property PublishAot=false\n\nConsole.WriteLine();\n";
        var scratchpad = test.Shell.Scratchpad;
        scratchpad.LookupDelay = TimeSpan.Zero;
        var asked = new List<string>();
        scratchpad.FindVersions = (id, _, _) =>
        {
            lock (asked) asked.Add(id);
            return Task.FromResult(new ScratchpadPackageSearch([("Humanizer.Core", "2.8.26"), ("Humanizer.Core", "3.0.0-beta.54"), ("Humanizer.Core", "2.14.1")], ""));
        };
        scratchpad.Suggest = (_, _, _) => Task.FromResult(new ScratchpadPackageSearch([("Humanizer", "2.14.1"), ("Humanizer.Core", "2.14.1")], ""));

        scratchpad.AddPackageCommand.Execute(null);
        Assert.True(scratchpad.IsAddPackageOpen);
        Assert.False(scratchpad.ConfirmAddPackageCommand.CanExecute(null));

        scratchpad.PackageId = "Humanizer..Core";
        Assert.Equal("A package id is letters, digits and underscores, in parts joined by single dots or dashes (for example Humanizer.Core).", scratchpad.PackageIdError);
        scratchpad.PackageId = "Humanizer.Core";
        Assert.Equal("", scratchpad.PackageIdError);
        await UntilAsync(() => scratchpad.Versions.Count > 0 && scratchpad.Suggestions.Count > 0, "the versions and suggestions");

        Assert.Equal(["Latest stable (2.14.1)", "3.0.0-beta.54 (prerelease)", "2.14.1", "2.8.26"], scratchpad.Versions.Select(choice => choice.Label));
        Assert.Equal("2.14.1", scratchpad.SelectedVersion!.Version);
        Assert.Equal(["Humanizer"], scratchpad.Suggestions);
        lock (asked) Assert.Equal(["Humanizer.Core"], asked);
        Assert.True(scratchpad.ConfirmAddPackageCommand.CanExecute(null));

        scratchpad.ConfirmAddPackageCommand.Execute(null);

        Assert.Equal("#:property PublishAot=false\n#:package Humanizer.Core@2.14.1\n\nConsole.WriteLine();\n", editor.State.Content);
        Assert.False(scratchpad.IsOverlayOpen);
        Assert.Equal("Added #:package Humanizer.Core@2.14.1. The next run restores it.", test.Shell.Status);
    }

    [Fact]
    public async Task AddPackageWithoutAnswerFromTheSourcesOffersTheFloatingVersion()
    {
        await using var test = new ShellTestContext();
        await NewAsync(test);
        var scratchpad = test.Shell.Scratchpad;
        scratchpad.LookupDelay = TimeSpan.Zero;
        scratchpad.FindVersions = (_, _, _) => Task.FromResult(new ScratchpadPackageSearch([], "Unable to load the service index for source https://api.nuget.org/v3/index.json."));
        scratchpad.Suggest = (_, _, _) => Task.FromResult(ScratchpadPackageSearch.Empty);

        scratchpad.AddPackageCommand.Execute(null);
        scratchpad.PackageId = "Humanizer.Core";
        await UntilAsync(() => scratchpad.Versions.Count > 0, "the fallback version");

        Assert.Equal("Latest stable when it runs (@*)", Assert.Single(scratchpad.Versions).Label);
        Assert.Equal("Could not read the versions: Unable to load the service index for source https://api.nuget.org/v3/index.json.", scratchpad.LookupStatus);
        scratchpad.ConfirmAddPackageCommand.Execute(null);
        // The starting program's lines end the way the system's do.
        Assert.Contains("#:property PublishAot=false" + Environment.NewLine + "#:package Humanizer.Core@*" + Environment.NewLine, test.Shell.ActiveDocument!.State.Content, StringComparison.Ordinal);
    }

    private sealed class FakeRunner : IScratchpadRunner
    {
        public ScratchpadSdkCheck Sdk { get; init; } = new(true, "10.0.405", "");
        public IReadOnlyList<string> Lines { get; init; } = ["Hello"];
        public TimeSpan? BuildTime { get; init; }
        public ScratchpadRunResult Result { get; init; } = new(0, false, false, TimeSpan.FromMilliseconds(300), null, [], []);
        public bool WaitForStop { get; init; }
        public string? RanFile { get; private set; }
        public string? ContentWhenRun { get; private set; }
        public volatile bool Started;
        public bool WasCancelled { get; private set; }

        public Task<ScratchpadSdkCheck> CheckSdkAsync(string directory, CancellationToken cancellationToken) => Task.FromResult(Sdk);

        public async Task<ScratchpadRunResult> RunAsync(string file, IScratchpadRunListener listener, CancellationToken cancellationToken)
        {
            RanFile = file;
            ContentWhenRun = await File.ReadAllTextAsync(file, cancellationToken);
            listener.PhaseChanged(ScratchpadPhase.Building, null);
            listener.PhaseChanged(ScratchpadPhase.Running, BuildTime);
            foreach (var line in Lines) listener.Line(line, false);
            Started = true;
            if (!WaitForStop) return Result;
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                WasCancelled = true;
            }
            return new(null, true, false, TimeSpan.FromSeconds(1), null, [], []);
        }
    }
}
