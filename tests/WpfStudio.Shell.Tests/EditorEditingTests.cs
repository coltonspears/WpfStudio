using System.Windows.Documents;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;
using WpfStudio.Workspace;
using WpfStudio.Core.Git;

namespace WpfStudio.Shell.Tests;

/// <summary>Keys and line commands, through a real editor control: what is typed, what the buffer holds and where the caret ends up.</summary>
public sealed class EditorEditingTests
{
    private static string Text(EditorSurface editor) => editor.Text.Replace("\r\n", "\n");

    /// <summary>The editor's text with | where the caret is.</summary>
    private static string Marked(EditorSurface editor) => editor.Text.Insert(editor.CaretOffset, "|").Replace("\r\n", "\n");

    private static Task WithEditorAsync(string name, string source, Action<EditorSurface, EditorViewModel, EditorPreferences> test) => WithEditorAsync(name, source, (editor, model, preferences) =>
    {
        test(editor, model, preferences);
        return Task.CompletedTask;
    });

    private static Task WithEditorAsync(string name, string source, Func<EditorSurface, EditorViewModel, EditorPreferences, Task> test) => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), name), source.Replace("|", ""));
        var preferences = new EditorPreferences(new FontCatalog());
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { }) { Preferences = preferences };
        var editor = new EditorSurface { ViewModel = model };
        if (source.Contains('|')) editor.CaretOffset = source.IndexOf('|');
        await test(editor, model, preferences);
    });

    [Fact]
    public Task BackspaceOnAnIndentedBlankLineRemovesItAndUndoBringsItBack() => WithEditorAsync("Blank.cs", "class C\n{\n    |\n}", (editor, model, preferences) =>
    {
        EditingCommands.Backspace.Execute(null, editor.TextArea);
        Assert.Equal("class C\n{|\n}", Marked(editor));
        Assert.Equal("class C\n{\n}", model.State.Content.Replace("\r\n", "\n"));
        editor.Undo();
        Assert.Equal("class C\n{\n    \n}", Text(editor));

        // With the setting off, Backspace is the editor's own: one character.
        preferences.SmartBackspace = false;
        editor.CaretOffset = editor.Text.IndexOf("    ", StringComparison.Ordinal) + 4;
        EditingCommands.Backspace.Execute(null, editor.TextArea);
        Assert.Equal("class C\n{\n   |\n}", Marked(editor));
    });

    [Fact]
    public Task BracketsAndQuotesArePairedTypedThroughAndRemovedTogether() => WithEditorAsync("Pairs.cs", "class C\n{\n    void M()\n    {\n        Run|\n    }\n}", (editor, _, preferences) =>
    {
        editor.TextArea.PerformTextInput("(");
        Assert.Contains("        Run(|)\n", Marked(editor));
        editor.TextArea.PerformTextInput("\"");
        Assert.Contains("        Run(\"|\")\n", Marked(editor));
        editor.TextArea.PerformTextInput("a");
        editor.TextArea.PerformTextInput("\"");
        editor.TextArea.PerformTextInput(")");
        Assert.Contains("        Run(\"a\")|\n", Marked(editor));
        EditingCommands.Backspace.Execute(null, editor.TextArea);
        Assert.Contains("        Run(\"a\"|\n", Marked(editor));

        editor.TextArea.PerformTextInput(")");
        editor.TextArea.PerformTextInput("[");
        Assert.Contains("Run(\"a\")[|]", Marked(editor));
        EditingCommands.Backspace.Execute(null, editor.TextArea);
        Assert.Contains("Run(\"a\")|\n", Marked(editor));

        // A selection is wrapped, not replaced.
        int start = editor.Text.IndexOf("Run", StringComparison.Ordinal);
        editor.Select(start, "Run(\"a\")".Length);
        editor.TextArea.PerformTextInput("(");
        Assert.Contains("        (Run(\"a\"))|\n", Marked(editor));

        preferences.AutoCloseBrackets = false;
        editor.TextArea.PerformTextInput("(");
        Assert.Contains("(Run(\"a\"))(|\n", Marked(editor));
    });

    [Fact]
    public Task EnterKeepsStatementsLinedUp() => WithEditorAsync("Enter.cs", "class C\n{\n    void M()\n    {\n        if (ready)|\n    }\n}", (editor, _, _) =>
    {
        editor.TextArea.PerformTextInput("\n");
        foreach (char c in "Run();") editor.TextArea.PerformTextInput(c.ToString());
        Assert.Contains("        if (ready)\n            Run();|\n", Marked(editor));
        editor.TextArea.PerformTextInput("\n");
        Assert.Contains("        if (ready)\n            Run();\n        |\n    }", Marked(editor));
    });

    [Fact]
    public Task LinesAreDuplicatedMovedAndOpened() => WithEditorAsync("Lines.cs", "one\n  t|wo\nthree", (editor, _, _) =>
    {
        editor.DuplicateLines();
        Assert.Equal("one\n  two\n  t|wo\nthree", Marked(editor));
        editor.MoveLines(up: true);
        editor.MoveLines(up: true);
        Assert.Equal("  t|wo\none\n  two\nthree", Marked(editor));
        editor.MoveLines(up: true); // Already first.
        editor.MoveLines(up: false);
        Assert.Equal("one\n  t|wo\n  two\nthree", Marked(editor));

        // A selection moves as whole lines and stays selected, and the last line keeps having no line break.
        int first = editor.Text.IndexOf('t');
        editor.Select(first, editor.Text.IndexOf("three", StringComparison.Ordinal) - 1 - first);
        var selected = editor.SelectedText;
        editor.MoveLines(up: false);
        Assert.Equal("one\nthree\n  two\n  two", Text(editor));
        Assert.Equal(selected, editor.SelectedText);

        editor.Select(0, 0);
        editor.CaretOffset = editor.Text.IndexOf("three", StringComparison.Ordinal) + 2;
        editor.DuplicateLines();
        editor.OpenLine(above: true);
        Assert.Equal("one\nthree\n|\nthree\n  two\n  two", Marked(editor));
        editor.CaretOffset = editor.Text.Length - 1;
        editor.OpenLine(above: false);
        Assert.Equal("one\nthree\n\nthree\n  two\n  two\n  |", Marked(editor));

        // Duplicating a selection inside a line repeats it after itself and selects the copy.
        editor.Select(0, 2);
        editor.DuplicateLines();
        Assert.StartsWith("onone\n", Text(editor));
        Assert.Equal("on", editor.SelectedText);
        Assert.Equal(2, editor.SelectionStart);
    });

    [Fact]
    public Task ASelectionWithItsLineBreakMovesBelowALastLineThatHasNone() => WithEditorAsync("Last.cs", "a\nb\nc", (editor, _, _) =>
    {
        // The break selected with "b" stays between the lines, so at the end of the document the selection is the line alone.
        editor.Select(2, 2);
        editor.MoveLines(up: false);
        Assert.Equal("a\nc\nb", Text(editor));
        Assert.Equal("b", editor.SelectedText);
        Assert.Equal(editor.Document.TextLength, editor.CaretOffset);
        editor.MoveLines(up: false); // Already last.
        editor.MoveLines(up: true);
        Assert.Equal("a\nb\nc", Text(editor));
        Assert.Equal("b", editor.SelectedText);

        // The same with the caret at the selection's start.
        editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(editor.TextArea, 4, 2);
        editor.CaretOffset = 2;
        editor.MoveLines(up: false);
        Assert.Equal("a\nc\nb", Text(editor));
        Assert.Equal("b", editor.SelectedText);
        Assert.Equal(4, editor.CaretOffset);
    });

    [Fact]
    public Task CommentingTogglesLinesInCSharp() => WithEditorAsync("Comment.cs", "class C\n{\n    void M()\n    {\n        |Run();\n\n        if (a)\n            Stop();\n    }\n}", (editor, _, _) =>
    {
        Assert.True(editor.ToggleComment());
        Assert.Contains("        // Run();\n", Text(editor));
        Assert.True(editor.ToggleComment());
        Assert.Contains("        Run();\n", Text(editor));

        // Several lines take the marker at their shallowest indentation; blank lines are left alone.
        int start = editor.Text.IndexOf("Run();", StringComparison.Ordinal), end = editor.Text.IndexOf("Stop();", StringComparison.Ordinal) + 3;
        editor.Select(start, end - start);
        editor.ToggleComment();
        Assert.Contains("        // Run();\n\n        // if (a)\n        //     Stop();\n", Text(editor));
        editor.ToggleComment();
        Assert.Contains("        Run();\n\n        if (a)\n            Stop();\n", Text(editor));
    });

    [Fact]
    public Task CommentingWrapsXamlAndUnwrapsIt() => WithEditorAsync("Comment.xaml", "<Grid>\n    |<Button Content=\"Go\" />\n</Grid>", (editor, _, _) =>
    {
        Assert.True(editor.ToggleComment());
        Assert.Equal("<Grid>\n    <!-- <Button Content=\"Go\" /> -->\n</Grid>", Text(editor));
        Assert.True(editor.ToggleComment());
        Assert.Equal("<Grid>\n    <Button Content=\"Go\" />\n</Grid>", Text(editor));
    });

    [Theory]
    [InlineData("App.csproj", "<Project>\n  |<PropertyGroup />\n</Project>", "  <!-- <PropertyGroup /> -->\n")]
    [InlineData("App.sln", "Global\n|EndGlobal\n", "# EndGlobal\n")]
    [InlineData("build.ps1", "|dotnet build\n", "# dotnet build\n")]
    public Task CommentingFollowsTheFileType(string name, string source, string commented) => WithEditorAsync(name, source, (editor, _, _) =>
    {
        Assert.True(editor.ToggleComment());
        Assert.Contains(commented, Text(editor), StringComparison.Ordinal);
        Assert.True(editor.ToggleComment());
        Assert.Equal(source.Replace("|", ""), Text(editor));
    });

    [Fact]
    public Task ATableHasNoComments() => WithEditorAsync("people.csv", "|a,b\n", (editor, _, _) =>
    {
        Assert.False(editor.ToggleComment());
        Assert.Equal("a,b\n", Text(editor));
    });

    [Fact]
    public Task AMemberSnippetGoesAfterTheCaretsMemberWithItsUsing() => WithEditorAsync("OrderViewModel.cs",
        "using System;\n\nnamespace Demo;\n\npublic partial class OrderViewModel\n{\n    public void Load()\n    {\n        Ru|n();\n    }\n}\n", (editor, model, _) =>
    {
        Assert.True(model.InsertMember(SnippetCatalog.Find("relayasync", ".cs")!, "CommunityToolkit.Mvvm.Input"));
        Assert.Equal("using System;\nusing CommunityToolkit.Mvvm.Input;\n\nnamespace Demo;\n\npublic partial class OrderViewModel\n{\n    public void Load()\n    {\n        Run();\n    }\n\n"
            + "    [RelayCommand]\n    private async Task LoadAsync(CancellationToken cancellationToken)\n    {\n        \n    }\n}\n", Text(editor));
        // One undo takes the member and the using away together.
        editor.Undo();
        Assert.DoesNotContain("RelayCommand", Text(editor));
        Assert.DoesNotContain("CommunityToolkit", Text(editor));
    });

    [Fact]
    public Task SnippetIndentationFollowsTheEditorsOwn() => WithEditorAsync("Tabs.cs", "class C\n{\n\tif|\n}", (editor, _, preferences) =>
    {
        editor.Options.ConvertTabsToSpaces = false;
        Assert.True(editor.TryExpandSnippet());
        Assert.Equal("class C\n{\n\tif (true)\n\t{\n\t\t\n\t}\n}", Text(editor));
    });

    [Fact]
    public Task ReplaceStepsThroughMatchesShowingEachBeforeItChanges() => WithEditorAsync("Replace.cs", "|int count = Count + count;\nreturn count;", (editor, model, _) =>
    {
        var panel = editor.FindPanel;
        Assert.True(EditorReplace.GetIsAvailable(panel));
        panel.SearchPattern = "count";
        panel.MatchCase = true;
        EditorReplace.SetText(panel, "total");

        // The first press only selects what would be replaced.
        var shown = EditorReplace.Next(panel, editor.TextArea);
        Assert.Equal(0, shown.Replaced);
        Assert.Equal("count", editor.SelectedText);
        Assert.Equal(4, editor.SelectionStart);
        Assert.Equal("int count = Count + count;\nreturn count;", Text(editor));

        // The next replaces it and moves on, leaving the differently cased name alone.
        Assert.Equal(1, EditorReplace.Next(panel, editor.TextArea).Replaced);
        Assert.Equal("int total = Count + count;\nreturn count;", Text(editor));
        Assert.Equal("int total = Count + ".Length, editor.SelectionStart);
        Assert.Equal("int total = Count + count;\nreturn count;", model.State.Content.Replace("\r\n", "\n"));

        // A selection that is not a match is not replaced: the caret was moved elsewhere in between.
        editor.Select(0, 3);
        Assert.Equal(0, EditorReplace.Next(panel, editor.TextArea).Replaced);
        Assert.Equal("int total = Count + count;\nreturn count;", Text(editor));

        Assert.Equal(1, EditorReplace.Next(panel, editor.TextArea).Replaced);
        var last = EditorReplace.Next(panel, editor.TextArea);
        Assert.Equal((1, "Replaced the last occurrence"), (last.Replaced, last.Status));
        Assert.Equal("int total = Count + total;\nreturn total;", Text(editor));
        Assert.Equal(0, EditorReplace.Next(panel, editor.TextArea).Replaced);
    });

    [Fact]
    public Task TheFindPanelCountsMatchesAndKeepsToASelection() => WithEditorAsync("Find.cs", "|int a = b;\nint c = b;\nint d = b;\nint e = b;", async (editor, _, _) =>
    {
        var panel = editor.FindPanel;
        Assert.True(EditorFind.GetHasSelectionSwitch(panel));
        panel.Open();
        panel.SearchPattern = "b";
        await UntilAsync(() => EditorFind.GetSummary(panel) == "1 of 4");
        panel.FindNext();
        await UntilAsync(() => EditorFind.GetSummary(panel) == "2 of 4");
        editor.Select(0, 3);
        await UntilAsync(() => EditorFind.GetSummary(panel) == "4");
        panel.SearchPattern = "nothing";
        await UntilAsync(() => EditorFind.GetSummary(panel) == "No matches");

        // Several lines are where to look, not what to look for.
        panel.SearchPattern = "b";
        int second = editor.Document.GetLineByNumber(2).Offset, third = editor.Document.GetLineByNumber(3).EndOffset;
        editor.Select(second, third - second);
        System.Windows.Input.ApplicationCommands.Find.Execute(null, editor.TextArea);
        Assert.True(EditorFind.GetInSelection(panel));
        await UntilAsync(() => EditorFind.GetSummary(panel) == "1 of 2");
        EditorReplace.SetText(panel, "bb");
        Assert.Equal(2, EditorReplace.All(panel, editor.TextArea).Replaced);
        Assert.Equal("int a = b;\nint c = bb;\nint d = bb;\nint e = b;", Text(editor));

        EditorFind.SetInSelection(panel, false);
        await UntilAsync(() => EditorFind.GetSummary(panel).EndsWith('6'));
        panel.Close();
    });

    [Fact]
    public Task ChangesSinceTheLastCommitAreSteppedThrough() => WithEditorAsync("Changes.cs", "|1\n2\n3\n4\n5", (_, model, _) =>
    {
        LineChange[] changes = [new(LineChangeKind.Added, 2, 2, ""), new(LineChangeKind.Deleted, 6, 0, "6")];
        typeof(EditorViewModel).GetProperty(nameof(EditorViewModel.LineChanges))!.SetValue(model, changes);
        var visited = new List<int>();
        model.NavigationChosen += (_, line, _) =>
        {
            visited.Add(line);
            model.State.CaretOffset = 2 * (line - 1);
        };
        Assert.True(model.GoToChange(forward: true));
        // The line that was after the last one is shown at the last one.
        Assert.True(model.GoToChange(forward: true));
        Assert.False(model.GoToChange(forward: true));
        Assert.True(model.GoToChange(forward: false));
        Assert.False(model.GoToChange(forward: false));
        Assert.Equal([2, 5, 2], visited);
    });

    [Fact]
    public Task ReplaceAllIsOneUndoAndFollowsTheFindPanelsSwitches() => WithEditorAsync("ReplaceAll.cs", "|var cost = Cost(costs, $cost);\nvar discount = cost;", (editor, _, _) =>
    {
        var panel = editor.FindPanel;
        var original = Text(editor);
        panel.SearchPattern = "cost";
        panel.WholeWords = true;
        // Plain text goes in as typed: a dollar sign is not a group reference.
        EditorReplace.SetText(panel, "$1");
        var all = EditorReplace.All(panel, editor.TextArea);
        Assert.Equal((4, "Replaced 4 occurrences"), (all.Replaced, all.Status));
        Assert.Equal("var $1 = $1(costs, $$1);\nvar discount = $1;", Text(editor));
        editor.Undo();
        Assert.Equal(original, Text(editor));

        // A regular expression's replacement can use what it captured.
        panel.WholeWords = false;
        panel.UseRegex = true;
        panel.MatchCase = true;
        panel.SearchPattern = @"var (\w+)";
        EditorReplace.SetText(panel, "decimal $1Total");
        Assert.Equal(2, EditorReplace.All(panel, editor.TextArea).Replaced);
        Assert.Equal("decimal costTotal = Cost(costs, $cost);\ndecimal discountTotal = cost;", Text(editor));

        // A pattern that cannot be read is said so, and nothing changes. The panel keeps such a pattern as typed: its
        // text box's binding swallows the complaint that a bare assignment like this one gets to see.
        Assert.Throws<ICSharpCode.AvalonEdit.Search.SearchPatternException>(() => panel.SearchPattern = "(");
        Assert.Equal("(", panel.SearchPattern);
        var invalid = EditorReplace.All(panel, editor.TextArea);
        Assert.Equal(0, invalid.Replaced);
        Assert.StartsWith("The search pattern is not valid", invalid.Status);
        Assert.Equal("decimal costTotal = Cost(costs, $cost);\ndecimal discountTotal = cost;", Text(editor));
        // Nor does it keep the search from being kept to a selection.
        editor.Select(0, 10);
        EditorFind.SetInSelection(panel, true);
        Assert.True(EditorFind.GetInSelection(panel));
        EditorFind.SetInSelection(panel, false);
        panel.UseRegex = false;
        panel.SearchPattern = "";
        Assert.Equal("Type what to find first", EditorReplace.Next(panel, editor.TextArea).Status);
    });

    [Fact]
    public void SignatureHelpPicksTheParameterAnArgumentGoesTo()
    {
        var plain = new SignatureEntry("M(int a, string b)", null, [new("a", "int", null, "int a"), new("b", "string", null, "string b")]);
        var open = new SignatureEntry("M(string format, params object[] values)", null, [new("format", "string", null, "string format"), new("values", "object[]", null, "params object[] values")]);
        Assert.Equal(0, EditorSignatureHelp.ActiveParameter(plain, 0));
        Assert.Equal(1, EditorSignatureHelp.ActiveParameter(plain, 1));
        // One argument too many has no parameter; with a params array every further argument is one of its elements.
        Assert.Equal(-1, EditorSignatureHelp.ActiveParameter(plain, 2));
        Assert.Equal(1, EditorSignatureHelp.ActiveParameter(open, 4));
        Assert.Equal(-1, EditorSignatureHelp.ActiveParameter(new SignatureEntry("M()", null, []), 0));

        // An argument written with a name goes to the parameter of that name, not to the one at its place in the call:
        // in M(b: "x", a: 1) the first argument is the second parameter.
        Assert.Equal(1, EditorSignatureHelp.ActiveParameter(plain, 0, "b"));
        Assert.Equal(0, EditorSignatureHelp.ActiveParameter(plain, 1, "a"));
        Assert.Equal(1, EditorSignatureHelp.ActiveParameter(open, 0, "values"));
        // An overload without a parameter of that name has none for it, whatever its position.
        Assert.Equal(-1, EditorSignatureHelp.ActiveParameter(plain, 0, "format"));
    }

    [Fact]
    public Task ReplaceStepsThroughMatchesThatHaveNoLength() => WithEditorAsync("Empty.cs", "one\n|two\n\nthree", (editor, _, _) =>
    {
        var panel = editor.FindPanel;
        panel.UseRegex = true;
        panel.SearchPattern = "^";
        EditorReplace.SetText(panel, "// ");

        // There is nothing to select, so the caret is put where the text would go, and the first press changes nothing.
        var shown = EditorReplace.Next(panel, editor.TextArea);
        Assert.Equal(0, shown.Replaced);
        Assert.Contains("no length", shown.Status);
        Assert.Equal("one\n|two\n\nthree", Marked(editor));

        // Each further press inserts there and moves to the next line's start, an empty line's included.
        Assert.Equal(1, EditorReplace.Next(panel, editor.TextArea).Replaced);
        Assert.Equal("one\n// two\n|\nthree", Marked(editor));
        Assert.Equal(1, EditorReplace.Next(panel, editor.TextArea).Replaced);
        Assert.Equal("one\n// two\n// \n|three", Marked(editor));

        // A caret moved elsewhere is not where a match was shown: the press shows the next one instead of inserting.
        editor.CaretOffset = 1;
        Assert.Equal(0, EditorReplace.Next(panel, editor.TextArea).Replaced);
        Assert.Equal("one\n|// two\n// \nthree", Marked(editor));
        // Nor is one that the text has changed around since, though the caret is still there.
        editor.Document.Insert(editor.Document.TextLength, "!");
        Assert.Equal(0, EditorReplace.Next(panel, editor.TextArea).Replaced);
        Assert.Equal("one\n|// two\n// \nthree!", Marked(editor));

        // Replace all inserts at every line as one undo step.
        var before = Text(editor);
        var all = EditorReplace.All(panel, editor.TextArea);
        Assert.Equal(4, all.Replaced);
        Assert.Equal("// one\n// // two\n// // \n// three!", Text(editor));
        editor.Undo();
        Assert.Equal(before, Text(editor));
    });

    [Fact]
    public Task ReplacingBeforeALookaheadMovesOnInsteadOfInsertingThereAgain() => WithEditorAsync("Ahead.cs", "|count = count + 1;", (editor, _, _) =>
    {
        var panel = editor.FindPanel;
        panel.UseRegex = true;
        panel.MatchCase = true;
        panel.SearchPattern = "(?=count)";
        EditorReplace.SetText(panel, "_");
        Assert.Equal(0, EditorReplace.Next(panel, editor.TextArea).Replaced);
        // After the insertion the lookahead still matches where the caret now is; the next one is the one after it.
        Assert.Equal(1, EditorReplace.Next(panel, editor.TextArea).Replaced);
        Assert.Equal("_count = |count + 1;", Marked(editor));
        // Past the last one the search comes round from the top, where a pattern that still matches what it produced is found again.
        Assert.Equal(1, EditorReplace.Next(panel, editor.TextArea).Replaced);
        Assert.Equal("_|count = _count + 1;", Marked(editor));

        // With one place only, coming round to it is the end: it is not replaced over and over.
        editor.Document.Text = "count";
        editor.CaretOffset = 0;
        Assert.Equal(0, EditorReplace.Next(panel, editor.TextArea).Replaced);
        var only = EditorReplace.Next(panel, editor.TextArea);
        Assert.Equal((1, "Replaced the last occurrence"), (only.Replaced, only.Status));
        Assert.Equal("_|count", Marked(editor));
        Assert.Equal(0, EditorReplace.Next(panel, editor.TextArea).Replaced);
        Assert.Equal("_|count", Marked(editor));
    });
}
