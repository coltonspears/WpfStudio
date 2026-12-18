using System.Windows;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.ClipboardHistory;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Text.ClipboardHistory;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Edit › Paste from history and Edit › Paste as in the shell, through a real editor control and a fake clipboard: what
/// is kept, what is pasted where, that a paste is one undo step, and what is refused.
/// </summary>
public sealed class ClipboardHistoryShellTests
{
    private static string Text(EditorSurface editor) => editor.Text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>Opens a file in the shell with a real editor attached to it, the caret at | in <paramref name="source"/>.</summary>
    private static async Task<(EditorSurface Editor, EditorViewModel Document)> OpenAsync(ShellTestContext test, string name, string source)
    {
        var path = await test.CreateFileAsync(name, source.Replace("|", "", StringComparison.Ordinal));
        await test.Shell.OpenDocumentAsync(path);
        var document = test.Shell.ActiveDocument!;
        var editor = new EditorSurface { ViewModel = document };
        var caret = source.IndexOf('|', StringComparison.Ordinal);
        if (caret >= 0) editor.CaretOffset = caret;
        return (editor, document);
    }

    // What a Copy in the editor hands the history: the data AvalonEdit builds for the selection, as the class handler reads it.
    private static void Copy(ShellViewModel shell, EditorSurface editor, int start, int length)
    {
        editor.Select(start, length);
        var data = editor.TextArea.Selection.CreateDataObject(editor.TextArea);
        shell.RecordEditorCopy(ClipboardHistoryCapture.Read(editor.TextArea, data, DateTimeOffset.Now)!);
    }

    [Fact]
    public Task PastingTheOlderOfTwoCopiesInsertsItAsOneUndoStepAndPutsItOnTheClipboard() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        const string source = "class A { }\nclass B { }\n|";
        var (editor, document) = await OpenAsync(test, "Copies.cs", source);
        Copy(test.Shell, editor, 0, "class A { }".Length);
        Copy(test.Shell, editor, "class A { }\n".Length, "class B { }".Length);
        Assert.Equal(["class B { }", "class A { }"], test.Shell.ClipboardHistoryEntries.Select(entry => entry.Text));
        Assert.Equal(Path.GetFullPath(document.State.Path), Path.GetFullPath(test.Shell.ClipboardHistoryEntries[0].SourcePath!));
        editor.Select(source.IndexOf('|', StringComparison.Ordinal), 0);

        test.Shell.PasteFromHistoryCommand.Execute(null);
        var picker = test.Shell.ClipboardHistory;
        Assert.True(picker.IsOpen);
        Assert.Equal(["class B { }", "class A { }"], picker.Rows.Select(row => row.FirstLine));
        Assert.Equal("Copies.cs", picker.Rows[0].Source);
        Assert.Equal("class B { }", picker.Preview);
        picker.NextCommand.Execute(null);
        Assert.Equal("class A { }", picker.Preview);
        picker.PasteCommand.Execute(null);

        Assert.False(picker.IsOpen);
        Assert.Equal("class A { }\nclass B { }\nclass A { }", Text(editor));
        Assert.Equal(Text(editor), document.State.Content.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Equal(editor.Text.Length, editor.CaretOffset);
        Assert.Equal("class A { }", test.Desktop.Copied[^1]);
        Assert.Equal("class A { }", test.Shell.ClipboardHistoryEntries[0].Text);
        editor.Undo();
        Assert.Equal("class A { }\nclass B { }\n", Text(editor));
    });

    [Fact]
    public Task APastedEntryReplacesTheSelection() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (editor, _) = await OpenAsync(test, "Select.cs", "var name = old;\n");
        test.Shell.RecordEditorCopy(new("fresh", DateTimeOffset.Now));
        editor.Select("var name = ".Length, "old".Length);
        test.Shell.PasteFromHistoryCommand.Execute(null);
        Assert.True(test.Shell.ClipboardHistory.PasteNumber(1));
        Assert.Equal("var name = fresh;\n", Text(editor));
        Assert.Equal(0, editor.SelectionLength);
        editor.Undo();
        Assert.Equal("var name = old;\n", Text(editor));
    });

    [Fact]
    public Task ANumberKeyPastesThatEntry() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (editor, _) = await OpenAsync(test, "Numbers.cs", "|");
        foreach (var text in new[] { "one", "two", "three" }) test.Shell.RecordEditorCopy(new(text, DateTimeOffset.Now));
        test.Shell.PasteFromHistoryCommand.Execute(null);
        var picker = test.Shell.ClipboardHistory;
        Assert.Equal(["1", "2", "3"], picker.Rows.Select(row => row.NumberLabel));
        Assert.False(picker.PasteNumber(4));
        Assert.True(picker.IsOpen);
        Assert.True(picker.PasteNumber(3));
        Assert.Equal("one", Text(editor));
        Assert.Equal("one", test.Desktop.Copied[^1]);
        Assert.Equal(["one", "three", "two"], test.Shell.ClipboardHistoryEntries.Select(entry => entry.Text));
    });

    [Fact]
    public Task EntriesCanBeFilteredDeletedAndCleared() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        await OpenAsync(test, "Forget.cs", "|");
        foreach (var text in new[] { "alpha", "beta", "gamma" }) test.Shell.RecordEditorCopy(new(text, DateTimeOffset.Now));
        test.Shell.PasteFromHistoryCommand.Execute(null);
        var picker = test.Shell.ClipboardHistory;
        Assert.True(test.Shell.Designer.IsOverlayOpen); // The designer's native preview would draw over the picker.
        picker.Filter = "ET";
        Assert.Equal(["beta"], picker.Rows.Select(row => row.FirstLine));
        picker.Filter = "";
        picker.Selected = picker.Rows[1];
        picker.DeleteCommand.Execute(null);
        Assert.Equal(["gamma", "alpha"], test.Shell.ClipboardHistoryEntries.Select(entry => entry.Text));
        Assert.Equal(["gamma", "alpha"], picker.Rows.Select(row => row.FirstLine));
        Assert.Equal("alpha", picker.Selected!.FirstLine);
        picker.ClearCommand.Execute(null);
        Assert.Empty(test.Shell.ClipboardHistoryEntries);
        Assert.True(picker.IsEmpty);
        Assert.Equal("Clipboard history cleared", test.Shell.Status);
        picker.CloseCommand.Execute(null);
        Assert.False(picker.IsOpen);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
    });

    [Fact]
    public Task TheClipboardsOwnTextIsListedFirstAndAnOversizedCopyIsNotKept() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        await OpenAsync(test, "Outside.cs", "|");
        test.Shell.RecordEditorCopy(new(new string('x', ClipboardHistoryStore.DefaultMaxLength + 1), DateTimeOffset.Now));
        Assert.Empty(test.Shell.ClipboardHistoryEntries);
        test.Shell.RecordEditorCopy(new("kept", DateTimeOffset.Now));
        test.Desktop.ClipboardText = "copied in another application";
        test.Shell.PasteFromHistoryCommand.Execute(null);
        var picker = test.Shell.ClipboardHistory;
        Assert.Equal(["copied in another application", "kept"], picker.Rows.Select(row => row.FirstLine));
        Assert.Equal("Clipboard", picker.Rows[0].Source);
    });

    [Fact]
    public Task WithoutAnEditableEditorThePickerSaysSoAndStaysClosed() => ShellTestContext.OnUiThreadAsync(test =>
    {
        test.Shell.RecordEditorCopy(new("anything", DateTimeOffset.Now));
        test.Shell.PasteFromHistoryCommand.Execute(null);
        Assert.False(test.Shell.ClipboardHistory.IsOpen);
        Assert.Equal("Open a file you can edit to paste from the clipboard history", test.Shell.Status);
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheCopyHandlerKeepsTheShapeAndTheFile() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (editor, document) = await OpenAsync(test, "Shape.cs", "first\nsecond\n");
        var line = new DataObject(DataFormats.UnicodeText, "first\n");
        line.SetData(ClipboardHistoryCapture.WholeLineFormat, true);
        var entry = ClipboardHistoryCapture.Read(editor.TextArea, line, DateTimeOffset.Now)!;
        Assert.Equal(ClipboardHistoryShape.WholeLine, entry.Shape);
        Assert.Equal(Path.GetFullPath(document.State.Path), Path.GetFullPath(entry.SourcePath!));
        Assert.Null(ClipboardHistoryCapture.Read(editor.TextArea, new DataObject(DataFormats.UnicodeText, ""), DateTimeOffset.Now));

        // A whole line pastes above the caret's line, as Ctrl+V pastes it.
        test.Shell.RecordEditorCopy(entry);
        editor.CaretOffset = "first\nsec".Length;
        test.Shell.PasteFromHistoryCommand.Execute(null);
        Assert.True(test.Shell.ClipboardHistory.PasteNumber(1));
        Assert.Equal("first\nfirst\nsecond\n", Text(editor));
    });

    [Fact]
    public Task PasteAsCSharpStringLiteralInsertsTheEscapedTextAsOneUndoStep() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (editor, _) = await OpenAsync(test, "Literal.cs", "class C\n{\n    string s = |;\n}\n");
        test.Desktop.ClipboardText = "C:\\temp\\\"x\"\n";
        await test.Shell.PasteAsCommand.ExecuteAsync("CSharpString");
        Assert.Equal("class C\n{\n    string s = \"C:\\\\temp\\\\\\\"x\\\"\\n\";\n}\n", Text(editor));
        Assert.Equal("Pasted as C# string literal", test.Shell.Status);
        editor.Undo();
        Assert.Equal("class C\n{\n    string s = ;\n}\n", Text(editor));
    });

    [Fact]
    public Task PasteAsRawStringIndentsToTheCaretsLine() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (editor, _) = await OpenAsync(test, "Raw.cs", "class C\n{\n    string s = |;\n}\n");
        test.Desktop.ClipboardText = "{\n  \"a\": \"\"\"\"\n}";
        await test.Shell.PasteAsCommand.ExecuteAsync("RawString");
        Assert.Equal("class C\n{\n    string s = \"\"\"\"\"\n    {\n      \"a\": \"\"\"\"\n    }\n    \"\"\"\"\";\n}\n", Text(editor));
    });

    [Fact]
    public Task PasteJsonAsClassesInsertsTheTypesAndTheUsingsTheyNeedAsOneUndoStep() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        const string source = "using System;\n\nnamespace Models;\n\n|";
        var (editor, _) = await OpenAsync(test, "Person.cs", source);
        test.Desktop.ClipboardText = "{ \"firstName\": \"Ada\", \"age\": 36, \"address\": { \"city\": \"London\" } }";
        await test.Shell.PasteAsCommand.ExecuteAsync("JsonClasses");
        var text = Text(editor);
        Assert.StartsWith("using System;\nusing System.Text.Json.Serialization;\n\nnamespace Models;\n\npublic partial class Root\n{\n    [JsonPropertyName(\"firstName\")]\n    public string FirstName { get; set; }", text, StringComparison.Ordinal);
        Assert.Contains("public partial class Address", text, StringComparison.Ordinal);
        Assert.DoesNotContain("#nullable", text, StringComparison.Ordinal);
        Assert.DoesNotContain("namespace Models\n{", text, StringComparison.Ordinal);
        Assert.EndsWith("}", text, StringComparison.Ordinal);
        Assert.Equal(editor.Text.Length, editor.CaretOffset);
        editor.Undo();
        Assert.Equal(source.Replace("|", "", StringComparison.Ordinal), Text(editor));
    });

    [Fact]
    public Task JsonClassesAreNotPastedWhenTheCaretMovedWhileTheyWereGenerated() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        const string source = "class Keep { }\n|";
        var (editor, _) = await OpenAsync(test, "Moved.cs", source);
        // A sample large enough that generating its classes outlasts the selection change made below, on this thread.
        test.Desktop.ClipboardText = "[" + string.Join(",", Enumerable.Range(0, 2000).Select(i => "{ \"id\": " + i + ", \"name\": \"n" + i + "\", \"tags\": [\"a\"], \"child\": { \"x\": 1.5 } }")) + "]";
        var paste = test.Shell.PasteAsIntoAsync(WpfStudio.Core.Text.PasteAs.PasteAsKind.JsonClasses);
        editor.Select(0, "class Keep".Length);
        Assert.Equal("The caret moved while the classes were generated. Paste them again.", await paste);
        Assert.Equal(source.Replace("|", "", StringComparison.Ordinal), Text(editor));
    });

    [Fact]
    public Task TextThatIsNotJsonIsRefusedWithTheReason() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (editor, _) = await OpenAsync(test, "NotJson.cs", "class C { }\n|");
        test.Desktop.ClipboardText = "this is not JSON";
        await test.Shell.PasteAsCommand.ExecuteAsync("JsonClasses");
        Assert.StartsWith("The clipboard does not hold JSON: ", test.Shell.Status, StringComparison.Ordinal);
        Assert.Equal("class C { }\n", Text(editor));
        test.Desktop.ClipboardText = "[1, 2]";
        await test.Shell.PasteAsCommand.ExecuteAsync("JsonClasses");
        Assert.Equal("The JSON on the clipboard has no objects to generate classes for. Copy a JSON object or an array of objects.", test.Shell.Status);
        test.Desktop.ClipboardText = null;
        await test.Shell.PasteAsCommand.ExecuteAsync("CSharpString");
        Assert.Equal("The clipboard holds no text. Copy something and try again.", test.Shell.Status);
        Assert.Equal("class C { }\n", Text(editor));
    });

    [Fact]
    public Task AConversionIsRefusedInAFileItDoesNotSuit() => ShellTestContext.OnUiThreadAsync(async test =>
    {
        var (editor, document) = await OpenAsync(test, "Code.cs", "|");
        test.Desktop.ClipboardText = "<b>";
        await test.Shell.PasteAsCommand.ExecuteAsync("XmlEscaped");
        Assert.Equal("Paste as XML-escaped text works in XAML and XML files.", test.Shell.Status);
        Assert.Equal("", Text(editor));
        Assert.True(document.OffersPasteAsCSharp);
        Assert.False(document.OffersPasteAsXml);

        var (xamlEditor, xaml) = await OpenAsync(test, "View.xaml", "<TextBlock Text=\"|\" />");
        await test.Shell.PasteAsCommand.ExecuteAsync("XmlEscaped");
        Assert.Equal("<TextBlock Text=\"&lt;b&gt;\" />", Text(xamlEditor));
        Assert.True(xaml.OffersPasteAsXml);
        Assert.False(xaml.OffersPasteAsCSharp);
    });
}
