using WpfStudio.App.Controls;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.EditorConfig;

namespace WpfStudio.Shell.Tests;

/// <summary>Expand XAML abbreviation (Alt+Shift+E) and Wrap with XAML abbreviation (Alt+Shift+W), through the shell and a real editor.</summary>
public sealed class XamlAbbreviationShellTests
{
    private static string Text(EditorSurface editor) => editor.Text.Replace("\r\n", "\n", StringComparison.Ordinal);
    private static string Content(EditorViewModel document) => document.State.Content.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>Opens <paramref name="source"/> as a file of the shell, shown in an editor, with the caret at '|'.</summary>
    private static async Task<(EditorViewModel Document, EditorSurface Editor)> OpenAsync(ShellTestContext test, string name, string source)
    {
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync(name, source.Replace("|", "", StringComparison.Ordinal)));
        var document = test.Shell.ActiveDocument!;
        var editor = new EditorSurface { ViewModel = document };
        if (source.Contains('|', StringComparison.Ordinal)) editor.CaretOffset = source.IndexOf('|', StringComparison.Ordinal);
        return (document, editor);
    }

    [Fact]
    public Task ExpandingAtTheCaretReplacesOnlyTheAbbreviationAsOneUndoStep() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        const string source = "<Grid>\n    <Image />\n    <TextBlock />sp>btn*2|\n</Grid>";
        var (document, editor) = await OpenAsync(test, "Views/Expand.xaml", source);
        test.Shell.ExpandXamlAbbreviationCommand.Execute(null);
        const string expected = "<Grid>\n    <Image />\n    <TextBlock /><StackPanel>\n        <Button />\n        <Button />\n    </StackPanel>\n</Grid>";
        Assert.Equal(expected, Text(editor));
        Assert.Equal(expected, Content(document));
        Assert.Equal("Expanded `sp>btn*2`", test.Shell.Status);
        Assert.Equal(expected.IndexOf("</StackPanel>", StringComparison.Ordinal) + "</StackPanel>".Length, editor.CaretOffset);
        editor.Undo();
        Assert.Equal(source.Replace("|", "", StringComparison.Ordinal), Text(editor));
        Assert.False(editor.CanUndo);
    });

    [Fact]
    public Task AnEmptyValueIsATabStopTypedIntoInPlace() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (_, editor) = await OpenAsync(test, "Views/Stops.xaml", "<Grid>\n        tb[Text]|\n</Grid>");
        test.Shell.ExpandXamlAbbreviationCommand.Execute(null);
        Assert.Equal("<Grid>\n        <TextBlock Text=\"\" />\n</Grid>", Text(editor));
        Assert.Contains("Tab moves between them", test.Shell.Status, StringComparison.Ordinal);
        editor.TextArea.PerformTextInput("Hi");
        Assert.Equal("<Grid>\n        <TextBlock Text=\"Hi\" />\n</Grid>", Text(editor));
    });

    [Fact]
    public Task IndentationFollowsTheLine() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (_, editor) = await OpenAsync(test, "Views/Indent.xaml", "<Grid>\n        g>tb|\n</Grid>");
        test.Shell.ExpandXamlAbbreviationCommand.Execute(null);
        Assert.Equal("<Grid>\n        <Grid>\n            <TextBlock />\n        </Grid>\n</Grid>", Text(editor));
    });

    [Fact]
    public async Task WithoutAnEditorOnScreenTheFilesIndentationIsUsedAndTheCaretGoesToTheFirstEmptyValue()
    {
        await using var test = new ShellTestContext();
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("Views/Tabs.xaml", "<Grid>\n\t\tsp>tb[Text]+btn\n</Grid>"));
        var document = test.Shell.ActiveDocument!;
        document.IndentationOverride = new EditorIndentation(4, false, null);
        document.Navigate(document.State.Content.IndexOf("btn", StringComparison.Ordinal) + 3);
        test.Shell.ExpandXamlAbbreviationCommand.Execute(null);
        const string expected = "<Grid>\n\t\t<StackPanel>\n\t\t\t<TextBlock Text=\"\" />\n\t\t\t<Button />\n\t\t</StackPanel>\n</Grid>";
        Assert.Equal(expected, Content(document));
        Assert.Equal(expected.IndexOf("Text=\"", StringComparison.Ordinal) + 6, document.State.CaretOffset);
    }

    [Fact]
    public Task ABadAbbreviationChangesNothingAndSaysWhere() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        const string source = "<Grid>\n    Grid>>Button|\n</Grid>";
        var (document, editor) = await OpenAsync(test, "Views/Bad.xaml", source);
        test.Shell.ExpandXamlAbbreviationCommand.Execute(null);
        Assert.Equal("Expected an element name at 6 in `Grid>>Button`", test.Shell.Status);
        Assert.Equal(source.Replace("|", "", StringComparison.Ordinal), Text(editor));
        Assert.False(editor.CanUndo);
        Assert.False(document.State.IsDirty);
    });

    [Fact]
    public Task NothingBeforeTheCaretSaysWhatToType() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (_, editor) = await OpenAsync(test, "Views/Nothing.xaml", "<Grid>\n    |\n</Grid>");
        test.Shell.ExpandXamlAbbreviationCommand.Execute(null);
        Assert.StartsWith("Type an abbreviation before the caret", test.Shell.Status, StringComparison.Ordinal);
        Assert.False(editor.CanUndo);
    });

    [Fact]
    public Task WrapKeepsTheSelectedMarkupInsideTheInnermostElementAsOneUndoStep() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        const string source = "<Grid>\n    <Button />\n    <StackPanel>\n        <TextBlock />\n    </StackPanel>\n</Grid>";
        var (document, editor) = await OpenAsync(test, "Views/Wrap.xaml", source);
        int start = source.IndexOf("    <Button", StringComparison.Ordinal), end = source.IndexOf("</Grid>", StringComparison.Ordinal);
        editor.Select(start, end - start);
        test.Dialogs.Prompts.Enqueue("bd[Padding=4]>sp");
        await test.Shell.WrapWithXamlAbbreviationCommand.ExecuteAsync(null);
        const string expected = "<Grid>\n    <Border Padding=\"4\">\n        <StackPanel>\n            <Button />\n            <StackPanel>\n                <TextBlock />\n            </StackPanel>\n        </StackPanel>\n    </Border>\n</Grid>";
        Assert.Equal(expected, Text(editor));
        Assert.Equal(expected, Content(document));
        Assert.Equal("Wrapped in `bd[Padding=4]>sp`", test.Shell.Status);
        editor.Undo();
        Assert.Equal(source, Text(editor));
        Assert.False(editor.CanUndo);
    });

    [Fact]
    public async Task WrapWithoutASelectionWrapsTheElementAtTheCaretAndRemembersTheAbbreviation()
    {
        await using var test = new ShellTestContext();
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("Views/Caret.xaml", "<Grid>\n    <Image />\n    <Button Content=\"Save\" />\n</Grid>"));
        var document = test.Shell.ActiveDocument!;
        document.Navigate(document.State.Content.IndexOf("Save", StringComparison.Ordinal));
        test.Dialogs.Prompts.Enqueue("gb{Actions}");
        await test.Shell.WrapWithXamlAbbreviationCommand.ExecuteAsync(null);
        Assert.Equal("<Grid>\n    <Image />\n    <GroupBox Header=\"Actions\">\n        <Button Content=\"Save\" />\n    </GroupBox>\n</Grid>", Content(document));

        // A bad abbreviation leaves the file as it was and says why; the next prompt offers the last one that worked.
        document.Navigate(document.State.Content.IndexOf("<Image", StringComparison.Ordinal));
        test.Dialogs.Prompts.Enqueue("sp>");
        await test.Shell.WrapWithXamlAbbreviationCommand.ExecuteAsync(null);
        Assert.Equal("Expected an element name at 4 in `sp>`", test.Shell.Status);
        Assert.Contains("<GroupBox Header=\"Actions\">", Content(document), StringComparison.Ordinal);
        await test.Shell.WrapWithXamlAbbreviationCommand.ExecuteAsync(null); // Nothing queued: the prompt answers with what it offered.
        Assert.StartsWith("<Grid>\n    <GroupBox Header=\"Actions\">\n        <Image />\n    </GroupBox>", Content(document), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCommandsChangeNothingOutsideXaml()
    {
        await using var test = new ShellTestContext();
        const string source = "class C { } // sp>btn*2";
        await test.Shell.OpenDocumentAsync(await test.CreateFileAsync("Code.cs", source));
        var document = test.Shell.ActiveDocument!;
        document.Navigate(source.Length);
        test.Shell.ExpandXamlAbbreviationCommand.Execute(null);
        Assert.Equal("Open a XAML file to expand an abbreviation", test.Shell.Status);
        test.Dialogs.Prompts.Enqueue("bd");
        await test.Shell.WrapWithXamlAbbreviationCommand.ExecuteAsync(null);
        Assert.Equal("Open a XAML file to wrap markup in an abbreviation", test.Shell.Status);
        Assert.Single(test.Dialogs.Prompts); // It did not ask.
        Assert.Equal(source, document.State.Content);
    }

    [Fact]
    public async Task ThePaletteListsBothWithTheirShortcuts()
    {
        await using var test = new ShellTestContext();
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">abbreviation";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Expand XAML abbreviation" && entry.Shortcut == "Alt+Shift+E" && entry.Category == "WPF");
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Wrap with XAML abbreviation…" && entry.Shortcut == "Alt+Shift+W");
        Assert.Contains(test.Shell.Shortcuts, entry => entry.Shortcut == "Alt+Shift+E");
    }
}
