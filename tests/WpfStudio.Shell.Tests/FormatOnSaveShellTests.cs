using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.EditorConfig;
using WpfStudio.Core.Formatting;
using WpfStudio.Core.History;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Format on save, .editorconfig and code cleanup in the shell. XAML is formatted without the language worker here.</summary>
public sealed class FormatOnSaveShellTests
{
    // The formatter reflows only content it knows, so the test views declare the WPF namespace.
    private const string Presentation = " xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"";
    private static string X(string xaml) => xaml.Replace("<Grid>", "<Grid" + Presentation + ">", StringComparison.Ordinal);

    /// <summary>
    /// Opens a file with no sharing. A reader that is not the code under test, such as the language service loading the project or a
    /// virus scanner looking at a file just written, can have it open for a moment, so this waits up to a minute for the file to be free.
    /// A handle that stays open is still reported, with the error of the last try.
    /// </summary>
    private static async Task<FileStream> OpenAloneAsync(string path)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (waited.Elapsed < TimeSpan.FromMinutes(1)) { await Task.Delay(50); }
        }
    }

    [Fact]
    public async Task SavingFormatsOnlyTheLinesChangedSinceTheLastSave()
    {
        await using var test = new ShellTestContext();
        string saved = X("<Grid>\n<Button />\n<Border />\n</Grid>\n");
        string path = await test.CreateFileAsync("View.xaml", saved);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        test.Shell.Editor.Formatting.FormatOnSave = FormatOnSaveMode.ChangedLines;
        editor.State.Content = saved.Replace("<Border />", "<Border Tag=\"x\" />", StringComparison.Ordinal);

        await test.Shell.SaveCommand.ExecuteAsync(null);

        Assert.Equal(X("<Grid>\n<Button />\n    <Border Tag=\"x\" />\n</Grid>\n"), await File.ReadAllTextAsync(path));
        Assert.False(editor.State.IsDirty);
    }

    [Fact]
    public async Task SavingTheWholeFileFormatsEveryLineAndOffLeavesItAlone()
    {
        await using var test = new ShellTestContext();
        string text = X("<Grid>\n<Button />\n</Grid>\n");
        string path = await test.CreateFileAsync("View.xaml", text);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = text + "\n";
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal(text + "\n", await File.ReadAllTextAsync(path));

        test.Shell.Editor.Formatting.FormatOnSave = FormatOnSaveMode.WholeFile;
        editor.State.Content = text;
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal(X("<Grid>\n    <Button />\n</Grid>\n"), await File.ReadAllTextAsync(path));

        // The per-language switch turns XAML off.
        test.Shell.Editor.Formatting.FormatXamlOnSave = false;
        editor.State.Content = text;
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal(text, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task SavingWithoutFormattingWritesTheTextAsItIs()
    {
        await using var test = new ShellTestContext();
        string text = X("<Grid>\n<Button />  \n</Grid>\n");
        string path = await test.CreateFileAsync("View.xaml", text);
        await test.Shell.OpenDocumentAsync(path);
        test.Shell.Editor.Formatting.FormatOnSave = FormatOnSaveMode.WholeFile;
        test.Shell.ActiveDocument!.State.Content = text + "\n";

        await test.Shell.SaveAsIsCommand.ExecuteAsync(null);

        Assert.Equal(text + "\n", await File.ReadAllTextAsync(path));
        Assert.False(test.Shell.ActiveDocument.State.IsDirty);
    }

    [Fact]
    public async Task NextAndPreviousMemberStepThroughTheNamedElements()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("View.xaml", X("<Grid>\n  <Button Name=\"One\" />\n  <Border />\n  <Button Name=\"Two\" />\n</Grid>\n"));
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;

        await StepAsync(forward: true, line: 2);
        await StepAsync(forward: true, line: 4);
        Assert.False(await editor.GoToMemberAsync(forward: true));
        await StepAsync(forward: false, line: 2);
        // The root element.
        await StepAsync(forward: false, line: 1);
        Assert.False(await editor.GoToMemberAsync(forward: false));

        // The shell follows each step with the caret, a moment later.
        async Task StepAsync(bool forward, int line)
        {
            Assert.True(await editor.GoToMemberAsync(forward));
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (CaretLine() != line && waited.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(10);
            Assert.Equal(line, CaretLine());
        }

        int CaretLine() => editor.State.Content[..editor.State.CaretOffset].Count(letter => letter == '\n') + 1;
    }

    [Fact]
    public async Task AnEditorConfigDecidesIndentationLineEndingsAndTheFinalLineBreak()
    {
        await using var test = new ShellTestContext();
        await test.CreateFileAsync(".editorconfig", "root = true\n[*.xaml]\nindent_style = tab\nend_of_line = crlf\ninsert_final_newline = true\ntrim_trailing_whitespace = true\n");
        string path = await test.CreateFileAsync("View.xaml", X("<Grid><Button /></Grid>"));
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        Assert.False(editor.Indentation.UseSpaces);
        Assert.Equal("Tabs: 4", editor.IndentationLabel);
        Assert.Equal(Path.GetFullPath(Path.Combine(test.Root, ".editorconfig")), Path.GetFullPath(editor.Indentation.Source!));
        Assert.Contains(".editorconfig", editor.IndentationToolTip, StringComparison.Ordinal);

        test.Shell.Editor.Formatting.FormatOnSave = FormatOnSaveMode.WholeFile;
        editor.State.Content += " ";
        await test.Shell.SaveCommand.ExecuteAsync(null);

        Assert.Equal(X("<Grid>\r\n\t<Button />\r\n</Grid>\r\n"), await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task WithoutAnEditorConfigTheEditorSettingsDecide()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("Notes.txt", "a  \r\nb");
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        test.Shell.Editor.TabSize = 2;
        Assert.Equal("Spaces: 2", editor.IndentationLabel);
        Assert.Null(editor.Indentation.Source);
        test.Shell.Editor.TrimTrailingWhitespace = true;
        test.Shell.Editor.EnsureFinalNewline = true;
        editor.State.Content += "c";
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal("a\r\nbc\r\n", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task APlainSaveTrimsOutsideLiteralsOnlyAndConvertsNoLineBreaks()
    {
        await using var test = new ShellTestContext();
        await test.CreateFileAsync(".editorconfig", "root = true\n[*]\ntrim_trailing_whitespace = true\nend_of_line = lf\n");
        const string text = "class C\r\n{\r\n    string s = @\"line one   \r\nline two\t\r\n\";\r\n    // note   \r\n}\r\n";
        string path = await test.CreateFileAsync("C.cs", text);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        Assert.Equal(FormatOnSaveMode.Off, test.Shell.Editor.Formatting.FormatOnSave);
        editor.State.Content = text.Replace("{\r\n", "{   \r\n", StringComparison.Ordinal);

        await test.Shell.SaveCommand.ExecuteAsync(null);

        // The literal keeps its spaces, tab and CRLF; the comment and the edited line lose their trailing spaces; the
        // file's CRLF line breaks stay, although the .editorconfig says lf.
        Assert.Equal(text.Replace("// note   ", "// note", StringComparison.Ordinal), await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task TheTrimSettingLeavesLiteralsAloneAndUnreadableFilesUntrimmed()
    {
        await using var test = new ShellTestContext();
        test.Shell.Editor.TrimTrailingWhitespace = true;
        const string code = "class C { string s = \"\"\"\n    keep   \n    \"\"\"; }  \n";
        string csharp = await test.CreateFileAsync("C.cs", code);
        await test.Shell.OpenDocumentAsync(csharp);
        test.Shell.ActiveDocument!.State.Content = code + "\n";
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal("class C { string s = \"\"\"\n    keep   \n    \"\"\"; }\n\n", await File.ReadAllTextAsync(csharp));

        // A syntax error and a file type without a reader: nothing is trimmed, and the status says why.
        const string broken = "class C { string s = @\"open   \n";
        string unfinished = await test.CreateFileAsync("D.cs", broken);
        await test.Shell.OpenDocumentAsync(unfinished);
        test.Shell.ActiveDocument!.State.Content = broken + "  ";
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal(broken + "  ", await File.ReadAllTextAsync(unfinished));
        Assert.Contains("syntax errors", test.Shell.Status, StringComparison.Ordinal);

        string script = await test.CreateFileAsync("Run.ps1", "$a = @\"\nx  \n\"@\n");
        await test.Shell.OpenDocumentAsync(script);
        test.Shell.ActiveDocument!.State.Content += "  ";
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal("$a = @\"\nx  \n\"@\n  ", await File.ReadAllTextAsync(script));
        Assert.Contains("left as it is", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCharsetChangesOnlyWhenTheFileIsWrittenInIt()
    {
        await using var test = new ShellTestContext();
        await test.CreateFileAsync(".editorconfig", "root = true\n[*.txt]\ncharset = latin1\n");
        string path = await test.CreateFileAsync("Notes.txt", "a");
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        string original = editor.State.Encoding.WebName;
        Assert.NotEqual("iso-8859-1", original);
        editor.State.Content = "b";
        await File.WriteAllTextAsync(path, "changed outside");

        // The user declines to overwrite the external change: nothing is written, and the encoding stays.
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal("changed outside", await File.ReadAllTextAsync(path));
        Assert.Equal(original, editor.State.Encoding.WebName);

        test.Dialogs.Confirmations.Enqueue(true);
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal("b", await File.ReadAllTextAsync(path));
        Assert.Equal("iso-8859-1", editor.State.Encoding.WebName);
    }

    [Fact]
    public async Task GeneratedFilesAreSavedWithoutFormattingAndTheStatusSaysWhy()
    {
        await using var test = new ShellTestContext();
        string text = X("<!-- <auto-generated /> -->\n<Grid><Button /></Grid>");
        string path = await test.CreateFileAsync("Generated.xaml", text);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        test.Shell.Editor.Formatting.FormatOnSave = FormatOnSaveMode.WholeFile;
        // Neither the whitespace settings nor format on save touch a generated file.
        test.Shell.Editor.TrimTrailingWhitespace = true;
        test.Shell.Editor.EnsureFinalNewline = true;
        editor.State.Content = text + " ";
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal(text + " ", await File.ReadAllTextAsync(path));
        Assert.Contains("generated code", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CodeCleanupFormatsAndTidiesTheActiveDocumentWithoutSaving()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("View.xaml", X("<Grid><Button />   \n</Grid>"));
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;

        await test.Shell.CleanupActiveDocumentCommand.ExecuteAsync(null);

        Assert.Equal(X("<Grid>\n    <Button />\n</Grid>\n"), editor.State.Content);
        Assert.True(editor.State.IsDirty);
        Assert.StartsWith("Cleaned up View.xaml", test.Shell.Status, StringComparison.Ordinal);
        await test.Shell.CleanupActiveDocumentCommand.ExecuteAsync(null);
        Assert.StartsWith("View.xaml is already clean", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CleanupSynchronizesUnsavedCSharpBeforeTrustingProjectTypesForXaml()
    {
        await using var test = new ShellTestContext();
        const string presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        const string metadata = "using System.Windows.Markup;\n[assembly: XmlnsDefinition(\"urn:custom\", \"Shadow\")]\nnamespace Shadow { public class Grid { } }";
        const string inner = "<Grid><Button/><Button/></Grid>";
        string markup = "<Window xmlns=\"" + presentation + "\">" + inner + "</Window>";
        string project = await test.CreateFileAsync("Fixture.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF></PropertyGroup></Project>");
        string code = await test.CreateFileAsync("Namespaces.cs", metadata);
        string view = await test.CreateFileAsync("View.xaml", markup);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore, "Release"))).ExitCode);
        await test.Workspace.LoadAsync(new(project, "Release"));
        await test.Shell.OpenDocumentAsync(code);
        var codeEditor = test.Shell.ActiveDocument!;
        await codeEditor.SyncAsync();
        await test.Shell.OpenDocumentAsync(view);
        var xamlEditor = test.Shell.ActiveDocument!;
        var before = await test.Workspace.FormatXamlAsync(new(view, markup, xamlEditor.State.Version));
        Assert.DoesNotContain(inner, WorkspaceEditTransaction.ApplyTextEdits(markup, Assert.Single(before.Documents).Edits));

        // An unsaved mapping makes Grid ambiguous with the WPF type, so its children's spacing may matter. Clean up
        // at once, before the editor's analysis debounce has sent the C# change to the worker.
        codeEditor.State.Content = metadata.Replace("urn:custom", presentation, StringComparison.Ordinal);
        await test.Shell.CleanupActiveDocumentCommand.ExecuteAsync(null);

        Assert.Contains(inner, xamlEditor.State.Content);
        Assert.DoesNotContain("Formatting type refresh", test.Shell.Output);
        Assert.Equal(metadata, await File.ReadAllTextAsync(code));
        var after = await test.Workspace.FormatXamlAsync(new(view, markup, xamlEditor.State.Version));
        Assert.Contains(inner, WorkspaceEditTransaction.ApplyTextEdits(markup, Assert.Single(after.Documents).Edits));
    }

    [Fact]
    public Task SolutionCleanupLeavesOutReadOnlyFilesAndReportsAFileItCouldNotWrite() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var shell = test.Shell;
        const string source = "using System.Text;\nusing System;\n\nnamespace Shop;\npublic class {0} {{ }}\n";
        string project = await test.CreateFileAsync("Library.csproj", "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        string first = Path.GetFullPath(await test.CreateFileAsync("A.cs", string.Format(source, "A")));
        string readOnly = Path.GetFullPath(await test.CreateFileAsync("B.cs", string.Format(source, "B")));
        string locked = Path.GetFullPath(await test.CreateFileAsync("C.cs", string.Format(source, "C")));
        File.SetAttributes(readOnly, File.GetAttributes(readOnly) | FileAttributes.ReadOnly);
        try
        {
            Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
            await shell.LoadWorkspaceAsync(project);
            var pending = shell.CleanupSolutionCommand.ExecuteAsync(null);
            using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1)))
                while (!shell.IsPreviewOpen && !pending.IsCompleted) await Task.Delay(20, timeout.Token);
            Assert.True(shell.IsPreviewOpen, shell.Status);

            // The read-only file is named in the review and not offered; the review says closed files are saved at once.
            Assert.DoesNotContain(shell.ChangeReview.Changes, change => Path.GetFullPath(change.Path).Equals(readOnly, StringComparison.OrdinalIgnoreCase));
            Assert.Contains("B.cs", shell.ChangeReview.Warnings, StringComparison.Ordinal);
            Assert.Contains("Undo last workspace edit cannot restore them", shell.ChangeReview.Warnings, StringComparison.Ordinal);

            // C.cs is held open elsewhere while the changes are written. Local history cannot read it then either, and what it
            // says about that can follow the cleanup's own line in the status bar.
            var statuses = new List<string>();
            shell.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(shell.Status)) statuses.Add(shell.Status); };
            using (await OpenAloneAsync(locked))
            {
                shell.ChangeReview.AcceptCommand.Execute(null);
                await pending;
            }

            Assert.DoesNotContain("using System.Text;", await File.ReadAllTextAsync(first), StringComparison.Ordinal);
            Assert.Equal(string.Format(source, "B"), await File.ReadAllTextAsync(readOnly));
            Assert.Equal(string.Format(source, "C"), await File.ReadAllTextAsync(locked));
            // The text that could not be written is in a tab, unsaved, not in a hidden buffer.
            var tab = Assert.Single(shell.Documents, document => Path.GetFullPath(document.State.Path).Equals(locked, StringComparison.OrdinalIgnoreCase));
            Assert.True(tab.State.IsDirty);
            Assert.DoesNotContain("using System.Text;", tab.State.Content, StringComparison.Ordinal);
            Assert.Contains(statuses, status => status.Contains("could not be saved: C.cs", StringComparison.Ordinal));
            Assert.Contains("Code cleanup saved " + first, shell.Output, StringComparison.Ordinal);
            Assert.Contains("Code cleanup could not save " + locked, shell.Output, StringComparison.Ordinal);

            // Its tab opened while the file was still held, and the history has the text on disk all the same: the document
            // has it, so the file is not read again, and nothing follows the cleanup's line in the status bar.
            Assert.Contains("could not be saved: C.cs", shell.Status, StringComparison.Ordinal);
            await shell.History.ShowFileAsync(locked);
            Assert.Contains(shell.History.Items, item => item.Entry.Reason == LocalHistoryReason.Opened);
            Assert.DoesNotContain("Local history could not keep a version", shell.Output, StringComparison.Ordinal);
        }
        finally
        {
            File.SetAttributes(readOnly, File.GetAttributes(readOnly) & ~FileAttributes.ReadOnly);
        }
    });

    [Fact]
    public async Task TheStatusBarConvertsAFilesIndentationAndKeepsUsingIt()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("View.xaml", X("<Grid>\n    <Button />\n</Grid>\n"));
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;

        editor.ConvertIndentationCommand.Execute(new EditorIndentation(4, false, null));

        Assert.Equal(X("<Grid>\n\t<Button />\n</Grid>\n"), editor.State.Content);
        Assert.Equal("Tabs: 4", editor.IndentationLabel);
        Assert.Contains("until it is closed", editor.IndentationToolTip, StringComparison.Ordinal);
        editor.ConvertIndentationCommand.Execute(new EditorIndentation(2, true, null));
        Assert.Equal(X("<Grid>\n  <Button />\n</Grid>\n"), editor.State.Content);
    }

    [Fact]
    public async Task FormattingSettingsRoundTripWithTheEditorSettings()
    {
        await using var test = new ShellTestContext();
        var formatting = test.Shell.Editor.Formatting;
        formatting.FormatOnSave = FormatOnSaveMode.ChangedLines;
        formatting.CleanupOnSave = true;
        formatting.CleanupApplyCodeStyle = false;
        var settings = test.Shell.Editor.ToSettings();
        Assert.Equal(FormatOnSaveMode.ChangedLines, settings.Formatting.FormatOnSave);
        test.Shell.Editor.ResetCommand.Execute(null);
        Assert.Equal(FormatOnSaveMode.Off, formatting.FormatOnSave);
        test.Shell.Editor.Load(settings);
        Assert.True(formatting.CleanupOnSave);
        Assert.False(formatting.CleanupApplyCodeStyle);
        Assert.Equal(settings, test.Shell.Editor.ToSettings());
    }
}
