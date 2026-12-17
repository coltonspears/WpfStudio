using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.EditorConfig;
using WpfStudio.Core.Formatting;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Format on save, .editorconfig and code cleanup in the shell. XAML is formatted without the language worker here.</summary>
public sealed class FormatOnSaveShellTests
{
    // The formatter reflows only content it knows, so the test views declare the WPF namespace.
    private const string Presentation = " xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"";
    private static string X(string xaml) => xaml.Replace("<Grid>", "<Grid" + Presentation + ">", StringComparison.Ordinal);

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
