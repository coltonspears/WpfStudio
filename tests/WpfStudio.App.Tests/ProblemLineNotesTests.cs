using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.App.Tests;

/// <summary>Problems move with the text they are about, and their messages stand after its line when that is turned on.</summary>
public sealed class ProblemLineNotesTests
{
    private const string Code = "class A\n{\n    int one\n    int two = three;\n}\n";

    private static WorkspaceDiagnostic Problem(string severity, string message, string at) =>
        new("CS1", message, severity, "A.cs", 1, 1, Code.IndexOf(at, StringComparison.Ordinal), at.Length);

    [Fact]
    public Task TheWorstMessageStandsAfterItsLineAndMovesWithIt() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("A.cs", Code, editor =>
    {
        editor.ViewModel!.Diagnostics.ReplaceAll(
        [
            Problem("Warning", "'A.two' is never used", "two"),
            Problem("Error", "The name 'three' does not exist\nMore of it", "three"),
            Problem("Info", "Make it readonly", "one"),
        ]);
        Assert.Equal(("The name 'three' does not exist  (+1)", true), editor.Problems.NoteOf(4));
        Assert.Null(editor.Problems.NoteOf(3));
        Assert.True(editor.Problems.WidthAt(4) > 100);

        // A line typed above moves it down until the next analysis says so too.
        editor.Document.Insert(0, "using System;\n");
        Assert.Null(editor.Problems.NoteOf(4));
        Assert.Equal(("The name 'three' does not exist  (+1)", true), editor.Problems.NoteOf(5));
        var (start, problem) = editor.Problems.Between(0, editor.Document.TextLength).Last();
        Assert.Equal("three", editor.Document.GetText(start, problem.Length));

        // The code it was about is gone, and its message with it.
        editor.Document.Remove(start, problem.Length);
        Assert.Equal(("'A.two' is never used", false), editor.Problems.NoteOf(5));

        editor.ViewModel.Preferences!.ShowProblemsInLines = false;
        Assert.Equal(0, editor.Problems.WidthAt(5));
        return Task.CompletedTask;
    }, new EditorPreferences(new FontCatalog())
    {
        ShowProblemsInLines = true
    }));
}
