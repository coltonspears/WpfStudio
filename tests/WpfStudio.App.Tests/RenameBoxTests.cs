using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Tests;

public sealed class RenameBoxTests
{
    private const string Code = "int total = 1;\nreturn total;";

    [Fact]
    public Task TheBoxHoldsTheNameAndAnswersWithTheNewOne() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Rename.cs", Code, async editor =>
    {
        var answer = editor.ViewModel!.NamePrompter!(4, "total");
        Assert.True(editor.Renaming.IsAsking);
        Assert.Equal("total", editor.Renaming.Text);

        editor.Renaming.Text = "sum";
        editor.Renaming.Accept(review: true);
        Assert.Equal(new RenameAnswer("sum", true), await answer);
        Assert.False(editor.Renaming.IsAsking);
    }));

    [Theory]
    [InlineData("")]
    [InlineData("2nd")]
    [InlineData("a b")]
    public Task ANameThatCannotBeOneIsNotAnswered(string name) => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Rename.cs", Code, async editor =>
    {
        var answer = editor.Renaming.AskAsync(4, "total");
        string keys = editor.Renaming.Hint;
        editor.Renaming.Text = name;
        Assert.NotEqual(keys, editor.Renaming.Hint);
        editor.Renaming.Accept(review: false);
        Assert.True(editor.Renaming.IsAsking);

        editor.Renaming.Cancel();
        Assert.Null(await answer);
    }));

    [Fact]
    public Task ChangingTheTextOrAskingAgainLeavesTheNameAlone() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Rename.cs", Code, async editor =>
    {
        var first = editor.Renaming.AskAsync(4, "total");
        var second = editor.Renaming.AskAsync(4, "total");
        Assert.Null(await first);
        editor.Document.Insert(0, "// ");
        Assert.Null(await second);
        Assert.False(editor.Renaming.IsAsking);
    }));

    [Fact]
    public Task ANameThatIsScrolledAwayClosesTheBox() => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Rename.cs", Code + string.Concat(Enumerable.Repeat("\n// more", 200)), async editor =>
    {
        var answer = editor.Renaming.AskAsync(4, "total");
        editor.ScrollToLine(150);
        WpfTest.Settle();
        Assert.Null(await answer);
    }));
}
