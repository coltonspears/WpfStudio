using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Edit > Lines and case and Go to matching bracket, in a real editor control. A | is the caret and [ ] the selection.</summary>
public sealed class EditorTextCommandTests
{
    private static Task RunAsync(string name, string source, TextCommand command, string expected, bool runs = true) => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        var plain = source.Replace("«", "").Replace("»", "").Replace("|", "");
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), name), plain);
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { }) { Preferences = new EditorPreferences(new FontCatalog()) };
        var editor = new EditorSurface { ViewModel = model };
        if (source.Contains('|')) editor.CaretOffset = source.IndexOf('|');
        if (source.Contains('«')) editor.Select(source.IndexOf('«'), source.IndexOf('»') - source.IndexOf('«') - 1);
        Assert.Equal(runs, model.TextCommandRunner!(command));
        var marked = editor.SelectionLength > 0
            ? editor.Text.Insert(editor.SelectionStart + editor.SelectionLength, "»").Insert(editor.SelectionStart, "«")
            : editor.Text.Insert(editor.CaretOffset, "|");
        Assert.Equal(expected, marked);
        if (editor.Text == plain) return;
        editor.Undo();
        Assert.Equal(plain, editor.Text);
    });

    [Theory]
    [InlineData("a =|\n    b;\nc", TextCommand.JoinLines, "a =| b;\nc")]
    [InlineData("«a(\n  b\n»)", TextCommand.JoinLines, "a(|b\n)")]
    [InlineData("«c\nA\nb»", TextCommand.SortLines, "«A\nb\nc»")]
    [InlineData("«c\nA\nb»", TextCommand.SortLinesDescending, "«c\nb\nA»")]
    [InlineData("x\n«b\na\nb\n»y", TextCommand.RemoveDuplicateLines, "x\n«b\na»\ny")]
    [InlineData("var na|me = 1;", TextCommand.Uppercase, "var NA|ME = 1;")]
    [InlineData("«ONE Two» three", TextCommand.Lowercase, "«one two» three")]
    public Task ChangesText(string source, TextCommand command, string expected) => RunAsync("Edit.cs", source, command, expected);

    [Theory]
    [InlineData("if (a(|b)) { }", "if (a(b)|) { }")]
    [InlineData("if (a(b)|) { }", "if (a|(b)) { }")]
    [InlineData("void M() { if (x) { } y|; }", "void M() |{ if (x) { } y; }")]
    [InlineData("void M() |{ y; }", "void M() { y; }|")]
    public Task GoesToTheMatchingBracket(string source, string expected) => RunAsync("Match.cs", source, TextCommand.MatchingBracket, expected);

    [Theory]
    [InlineData("<Grid><Bu|tton>Go</Button></Grid>", "<Grid><Button>Go</Button>|</Grid>")]
    [InlineData("<Grid><Button>Go</But|ton></Grid>", "<Grid>|<Button>Go</Button></Grid>")]
    public Task GoesToTheMatchingTag(string source, string expected) => RunAsync("Match.xaml", source, TextCommand.MatchingBracket, expected);

    [Fact]
    public Task SelectsToTheMatchingBracket() => RunAsync("Select.cs", "f|(a, b);", TextCommand.SelectToMatchingBracket, "f«(a, b)»;");

    [Theory]
    [InlineData("one| line", TextCommand.SortLines)]
    [InlineData("the last|", TextCommand.JoinLines)]
    [InlineData("a | b", TextCommand.Uppercase)]
    [InlineData("no brackets|", TextCommand.MatchingBracket)]
    [InlineData("|", TextCommand.NextUse)]
    public Task SaysWhenThereIsNothingToActOn(string source, TextCommand command) => RunAsync("None.cs", source, command, source, runs: false);

    [Theory]
    [InlineData("na|me names name", TextCommand.NextUse, "name names |name")]
    [InlineData("name names name|", TextCommand.NextUse, "|name names name")]
    [InlineData("na|me names name", TextCommand.PreviousUse, "name names |name")]
    public Task GoesToTheSameWordInAFileWithoutSymbols(string source, TextCommand command, string expected) => RunAsync("Words.json", source, command, expected);
}
