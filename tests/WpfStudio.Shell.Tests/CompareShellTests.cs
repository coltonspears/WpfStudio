using System.Text;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Compare;
using WpfStudio.Contracts;
using WpfStudio.Core.Text.Compare;

namespace WpfStudio.Shell.Tests;

/// <summary>File > Compare with: each command opens the shared diff view with the expected sides and labels.</summary>
public sealed class CompareShellTests
{
    /// <summary>Answers each file picker from a queue and records where it started.</summary>
    private sealed class ComparePicker : IFileDialogService
    {
        public Queue<string?> Files { get; } = new();
        public List<(string Title, string? Folder)> Asked { get; } = [];
        public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null)
        {
            Asked.Add((title, initialDirectory));
            return Task.FromResult(Files.TryDequeue(out var path) ? path : null);
        }
        public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null) => Task.FromResult<string?>(null);
        public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null) => Task.FromResult<string?>(null);
    }

    private static ShellTestContext Create(ComparePicker picker, List<CompareSessionViewModel> shown)
    {
        var test = new ShellTestContext(configure: services => services.AddSingleton<IFileDialogService>(picker));
        test.Shell.ComparisonPresenter = shown.Add;
        return test;
    }

    // Written as bytes, so neither the machine's code page nor its newline decides what the comparison reads.
    private static async Task<string> WriteAsync(ShellTestContext test, string name, string text)
    {
        var path = Path.GetFullPath(Path.Combine(test.Root, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, new UTF8Encoding(false).GetBytes(text));
        return path;
    }

    [Fact]
    public async Task TwoFilesSelectedInSolutionExplorerAreComparedWithEachOther()
    {
        var shown = new List<CompareSessionViewModel>();
        await using var test = Create(new ComparePicker(), shown);
        string[] paths = [await WriteAsync(test, "Old.cs", "class Old;\n"), await WriteAsync(test, "New.cs", "class New;\n")];
        test.Shell.Explorer.ShowFiles(test.Root, paths);
        var files = test.Shell.Explorer.Nodes.Where(node => paths.Contains(node.Path)).ToDictionary(node => node.Name);
        test.Shell.Explorer.SelectAlone(files["Old.cs"]);
        await test.Shell.CompareSelectedFilesCommand.ExecuteAsync(null);
        Assert.Empty(shown);

        test.Shell.Explorer.Toggle(files["New.cs"]);
        await test.Shell.CompareSelectedFilesCommand.ExecuteAsync(null);
        Assert.Equal("Old.cs ↔ New.cs", Assert.Single(shown).Title);

        await test.Shell.Explorer.OpenSeveralCommand.ExecuteAsync(null);
        Assert.Equal(paths, test.Shell.Documents.Select(document => document.State.Path));
    }

    [Fact]
    public async Task ClipboardIsComparedWithTheEditorTextAndLabelledAsSuch()
    {
        var shown = new List<CompareSessionViewModel>();
        await using var test = Create(new ComparePicker(), shown);
        var path = await WriteAsync(test, "View.xaml", "<Grid/>\n");
        await test.Shell.OpenDocumentAsync(path);
        test.Desktop.ClipboardText = "<Grid>\n</Grid>\n";

        await test.Shell.CompareWithClipboardCommand.ExecuteAsync(null);

        var session = Assert.Single(shown);
        Assert.Same(session, Assert.Single(test.Shell.Comparisons));
        Assert.Equal((CompareSideKind.Clipboard, CompareSideKind.Editor), (session.Left.Kind, session.Right.Kind));
        Assert.Equal("Clipboard ↔ View.xaml", session.Title);
        Assert.Equal("Clipboard  ·  LF", session.OldLabel);
        Assert.Equal(path + "  ·  UTF-8  ·  LF", session.NewLabel);
        Assert.Equal(("<Grid>\n</Grid>\n", "<Grid/>\n"), (session.Before, session.After));
        Assert.Null(session.Message);
        Assert.Equal(path, session.FilePath);

        // Closing the comparison forgets it.
        session.Dispose();
        Assert.Empty(test.Shell.Comparisons);
    }

    [Fact]
    public async Task EmptyClipboardOpensNothingAndSaysSo()
    {
        var shown = new List<CompareSessionViewModel>();
        await using var test = Create(new ComparePicker(), shown);
        await test.Shell.OpenDocumentAsync(await WriteAsync(test, "A.cs", "class A { }\n"));
        test.Desktop.ClipboardText = null;
        await test.Shell.CompareWithClipboardCommand.ExecuteAsync(null);
        Assert.Empty(shown);
        Assert.StartsWith("The clipboard holds no text", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SavedVersionIsOnlyOfferedWithUnsavedEditsAndShowsThemOnTheRight()
    {
        var shown = new List<CompareSessionViewModel>();
        await using var test = Create(new ComparePicker(), shown);
        var path = await WriteAsync(test, "Customer.cs", "class Customer { }\n");
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        Assert.False(test.Shell.CompareWithSavedVersionCommand.CanExecute(null));

        var changes = 0;
        test.Shell.CompareWithSavedVersionCommand.CanExecuteChanged += (_, _) => changes++;
        editor.State.Content = "class Customer { int Id; }\n";
        Assert.True(test.Shell.CompareWithSavedVersionCommand.CanExecute(null));
        editor.State.Content = "class Customer { int Id; string Name; }\n";
        // Told once when it became possible, not on every keystroke.
        Assert.Equal(1, changes);

        await test.Shell.CompareWithSavedVersionCommand.ExecuteAsync(null);
        var session = Assert.Single(shown);
        Assert.Equal((CompareSideKind.SavedVersion, CompareSideKind.Editor), (session.Left.Kind, session.Right.Kind));
        Assert.Equal("Customer.cs (saved) ↔ Customer.cs", session.Title);
        Assert.Equal("Saved version on disk  ·  UTF-8  ·  LF", session.OldLabel);
        Assert.Equal(path + " (unsaved edits)  ·  UTF-8  ·  LF", session.NewLabel);
        Assert.Equal(("class Customer { }\n", "class Customer { int Id; string Name; }\n"), (session.Before, session.After));

        editor.State.Content = "class Customer { }\n";
        Assert.False(test.Shell.CompareWithSavedVersionCommand.CanExecute(null));
        session.Dispose();
    }

    [Fact]
    public Task EditingTheBufferRefreshesTheComparisonOnceTypingPauses() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shown = new List<CompareSessionViewModel>();
        test.Shell.ComparisonPresenter = shown.Add;
        var path = Path.GetFullPath(await test.CreateFileAsync("Model.cs", "class Model { }\n"));
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "class Model { int A; }\n";
        await test.Shell.CompareWithSavedVersionCommand.ExecuteAsync(null);
        var session = Assert.Single(shown);
        session.RefreshDelay = TimeSpan.FromMilliseconds(20);
        var refreshes = session.Refreshes;

        editor.State.Content = "class Model { int A; int B; }\n";
        editor.State.Content = "class Model { int A; int B; int C; }\n";
        // Nothing is read on the keystroke itself.
        Assert.Equal(refreshes, session.Refreshes);
        await UntilAsync(() => session.After == "class Model { int A; int B; int C; }\n", "the comparison to follow the edit");
        Assert.Equal("class Model { }\n", session.Before);
        // Both edits came before the pause, so they were read together.
        Assert.Equal(refreshes + 1, session.Refreshes);

        // A tab that closes leaves the comparison on the file on disk.
        Assert.True(await test.Shell.CloseDocumentAsync(editor, discardChanges: true));
        Assert.Equal(CompareSideKind.File, session.Right.Kind);
        await UntilAsync(() => session.After == "class Model { }\n", "the closed tab's file");
        Assert.Equal(CompareVerdictKind.Identical, session.Verdict);
        session.Dispose();
    });

    [Fact]
    public async Task CompareWithFilePicksInTheActiveFilesFolderWhenNoOtherTabIsOpen()
    {
        var picker = new ComparePicker();
        var shown = new List<CompareSessionViewModel>();
        await using var test = Create(picker, shown);
        var path = await WriteAsync(test, Path.Combine("Views", "Main.xaml"), "<Window/>\r\n");
        var other = await WriteAsync(test, Path.Combine("Old", "Main.xaml"), "<Window/>\n");
        await test.Shell.OpenDocumentAsync(path);
        picker.Files.Enqueue(other);

        await test.Shell.CompareWithFileCommand.ExecuteAsync(null);

        Assert.Equal(Path.GetDirectoryName(path), Assert.Single(picker.Asked).Folder);
        var session = Assert.Single(shown);
        Assert.Equal((CompareSideKind.Editor, CompareSideKind.File), (session.Left.Kind, session.Right.Kind));
        Assert.Equal(other, session.Right.Path);
        Assert.Equal(path + "  ·  UTF-8  ·  CRLF", session.OldLabel);
        Assert.Equal(other + "  ·  UTF-8  ·  LF", session.NewLabel);
        // A difference of line endings only is said, not shown as every line changed.
        Assert.Equal(CompareVerdictKind.LineEndingsOnly, session.Verdict);
        Assert.StartsWith("Only line endings differ (CRLF on the left, LF on the right)", session.Note, StringComparison.Ordinal);
        Assert.Equal("<Window/>\r\n", session.Before);

        // Turned off, each break is drawn, so the lines differ in the diff.
        session.IgnoreLineEndings = false;
        await UntilAsync(() => session.Before == "<Window/>␍␊\n", "line endings to be drawn");
        Assert.Equal("<Window/>␊\n", session.After);

        await session.SwapCommand.ExecuteAsync(null);
        Assert.Equal((CompareSideKind.File, CompareSideKind.Editor), (session.Left.Kind, session.Right.Kind));
        Assert.Equal(other + "  ·  UTF-8  ·  LF", session.OldLabel);
        session.Dispose();
    }

    [Fact]
    public async Task OtherOpenTabsAreOfferedBeforeTheFilePicker()
    {
        var picker = new ComparePicker();
        var shown = new List<CompareSessionViewModel>();
        await using var test = Create(picker, shown);
        var first = await WriteAsync(test, "First.cs", "class First { }\n");
        var second = await WriteAsync(test, "Second.cs", "class Second { }\n");
        await test.Shell.OpenDocumentAsync(second);
        await test.Shell.OpenDocumentAsync(first);

        await test.Shell.CompareWithFileCommand.ExecuteAsync(null);

        Assert.Empty(picker.Asked);
        Assert.True(test.Shell.Palette.IsOpen);
        Assert.Equal("> Compare with: ", test.Shell.Palette.Query);

        // Inside a comparison, each side's menu lists the open tabs, then browsing.
        test.Desktop.ClipboardText = "class Other { }\n";
        await test.Shell.CompareWithClipboardCommand.ExecuteAsync(null);
        var session = Assert.Single(shown);
        var choices = session.ChoicesFor(left: false);
        Assert.Equal(["Second.cs", "Browse for a file…"], choices.Select(choice => choice.Label));
        await choices[0].Choose();
        Assert.Equal(second, session.Right.Path);
        Assert.Equal("Clipboard ↔ Second.cs", session.Title);
        Assert.Equal("class Second { }\n", session.After);
        session.Dispose();
    }

    [Fact]
    public async Task TwoFilesAreComparedAndABinaryOneIsRefused()
    {
        var picker = new ComparePicker();
        var shown = new List<CompareSessionViewModel>();
        await using var test = Create(picker, shown);
        var left = await WriteAsync(test, "a.txt", "one\ntwo\n");
        var right = await WriteAsync(test, Path.Combine("other", "b.txt"), "one\nthree\n");
        picker.Files.Enqueue(left); picker.Files.Enqueue(right);

        await test.Shell.CompareTwoFilesCommand.ExecuteAsync(null);

        Assert.Equal(Path.GetDirectoryName(left), picker.Asked[1].Folder);
        var session = Assert.Single(shown);
        Assert.Equal("a.txt ↔ b.txt", session.Title);
        Assert.Equal(("one\ntwo\n", "one\nthree\n"), (session.Before, session.After));
        Assert.Equal(CompareVerdictKind.Different, session.Verdict);
        session.Dispose();

        var binary = Path.Combine(test.Root, "logo.png");
        await File.WriteAllBytesAsync(binary, [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00]);
        picker.Files.Enqueue(left); picker.Files.Enqueue(binary);
        await test.Shell.CompareTwoFilesCommand.ExecuteAsync(null);
        Assert.Single(shown);
        Assert.Empty(test.Shell.Comparisons);
        Assert.Equal(["Cannot compare: logo.png is a binary file. Only text files can be compared."], test.Dialogs.Errors);
    }
}
