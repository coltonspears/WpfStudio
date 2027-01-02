using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.ViewModels;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;

namespace WpfStudio.Shell.Tests.Languages;

/// <summary>
/// The commands for code in files of a language that only an extension knows.
/// </summary>
public sealed class OtherLanguageTests
{
    private const string Text = "let total = 1\r\nprint total\r\n";

    [Fact]
    public async Task DefinitionOpens()
    {
        var language = new ScriptedLanguage();
        await using var context = Create(language);
        var other = await context.CreateFileAsync("other.toy", "first\r\n  let far = 2\r\n");
        var editor = await OpenAsync(context, caret: 20);
        language.Definitions.Add(new CodeLocation(other, 2, 7));

        await context.Shell.GoToDefinitionCommand.ExecuteAsync(null);

        Assert.Equal(new CodePlace(editor.State.Path, 20) { SelectionStart = 20 }, Assert.Single(language.Asked));
        Assert.Equal(other, context.Shell.ActiveDocument?.State.Path);
    }

    [Fact]
    public async Task NoDefinitionIsSaid()
    {
        await using var context = Create(new ScriptedLanguage());
        var editor = await OpenAsync(context, caret: 20);

        await context.Shell.GoToDefinitionCommand.ExecuteAsync(null);

        Assert.Same(editor, context.Shell.ActiveDocument);
        Assert.Equal("Go to definition works in C# and XAML files, and in languages that an extension knows", context.Shell.Status);
    }

    [Fact]
    public async Task ReferencesShowTheirLines()
    {
        var language = new ScriptedLanguage();
        await using var context = Create(language);
        var editor = await OpenAsync(context, caret: 23);
        language.Uses.Add(new CodeLocation(editor.State.Path, 1, 5));
        language.Uses.Add(new CodeLocation(editor.State.Path, 2, 7));

        await context.Shell.FindReferencesCommand.ExecuteAsync(null);

        Assert.Equal("2 references to total in 1 file", context.Shell.SearchResultsTitle);
        Assert.Equal(["let total = 1", "print total"], context.Shell.SearchResults.Select(result => result.Text));
        Assert.All(context.Shell.SearchResults, result => Assert.Equal("total", result.Text.Substring(result.MatchStart, result.MatchLength)));
    }

    [Fact]
    public async Task RenameIsReviewedAndApplied()
    {
        var language = new ScriptedLanguage();
        await using var context = Create(language);
        var editor = await OpenAsync(context, caret: 23);
        language.Renaming = name => [new FileEdits(editor.State.Path, [new DocumentEdit(4, 5, name), new DocumentEdit(21, 5, name)])];
        context.Dialogs.Prompts.Enqueue("sum");

        var renaming = context.Shell.RenameSymbolCommand.ExecuteAsync(null);
        while (!context.Shell.IsPreviewOpen && !renaming.IsCompleted)
        {
            await Task.Delay(10);
        }

        context.Shell.ChangeReview.AcceptCommand.Execute(null);
        await renaming;

        Assert.Equal("let sum = 1\r\nprint sum\r\n", editor.State.Content);
        Assert.Equal("Rename total to sum", context.Shell.Status);
    }

    [Fact]
    public async Task FormatChangesTheText()
    {
        var language = new ScriptedLanguage
        {
            Layout = [new DocumentEdit(0, 0, "  "), new DocumentEdit(15, 0, "  ")]
        };
        await using var context = Create(language);
        var editor = await OpenAsync(context, caret: 3);

        await context.Shell.FormatCommand.ExecuteAsync(null);

        Assert.Equal("  let total = 1\r\n  print total\r\n", editor.State.Content);
        Assert.Equal(0, Assert.Single(language.Asked).SelectionLength);
    }

    [Fact]
    public async Task LayoutOfAnEarlierTextIsDropped()
    {
        var language = new ScriptedLanguage
        {
            Layout = [new DocumentEdit(0, 0, "  "), new DocumentEdit(15, 0, "  ")]
        };
        await using var context = Create(language);
        var editor = await OpenAsync(context, caret: 3);
        language.Meanwhile = () => editor.State.Content = "typed\r\n" + Text;

        await context.Shell.FormatCommand.ExecuteAsync(null);

        Assert.Equal("typed\r\n" + Text, editor.State.Content);
        Assert.Equal("The document changed. Request formatting again.", context.Shell.Status);
    }

    [Theory]
    [InlineData(true, "A document changed while the edit was being computed. Try again.")]
    [InlineData(false, "The code changed while the new name was looked for. Try again.")]
    public async Task RenamingOfAnEarlierTextIsDropped(bool isAnswered, string status)
    {
        var language = new ScriptedLanguage();
        await using var context = Create(language);
        var editor = await OpenAsync(context, caret: 23);
        language.Renaming = isAnswered ? name => [new FileEdits(editor.State.Path, [new DocumentEdit(4, 5, name), new DocumentEdit(21, 5, name)])] : null;
        language.Meanwhile = () => editor.State.Content = "typed\r\n" + Text;
        context.Dialogs.Prompts.Enqueue("sum");

        var renaming = context.Shell.RenameSymbolCommand.ExecuteAsync(null);
        await Task.WhenAny(renaming, Task.Delay(TimeSpan.FromSeconds(5)));

        Assert.False(context.Shell.IsPreviewOpen);
        Assert.Equal("typed\r\n" + Text, editor.State.Content);
        Assert.Equal(status, context.Shell.Status);
    }

    [Fact]
    public async Task ExtensionMayDoTheCommandsItself()
    {
        var language = new ScriptedLanguage();
        language.Own.UnionWith(Enum.GetValues<CodeCommand>());
        await using var context = Create(language);
        await context.Shell.OpenDocumentAsync(await context.CreateFileAsync("A.cs", "class A { }\r\n"));

        await context.Shell.GoToDefinitionCommand.ExecuteAsync(null);
        await context.Shell.FindReferencesCommand.ExecuteAsync(null);
        await context.Shell.RenameSymbolCommand.ExecuteAsync(null);
        await context.Shell.FormatCommand.ExecuteAsync(null);

        Assert.Equal([CodeCommand.GoToDefinition, CodeCommand.FindReferences, CodeCommand.Rename, CodeCommand.FormatDocument], language.Done);
        Assert.Empty(language.Asked);
        Assert.Empty(context.Shell.SearchResults);
    }

    private static ShellTestContext Create(ScriptedLanguage language)
    {
        var context = new ShellTestContext(configure: services => services.AddSingleton(language.Alone));
        context.Services.GetRequiredService<CodeHelp>().Begin();

        return context;
    }

    private static async Task<EditorViewModel> OpenAsync(ShellTestContext context, int caret)
    {
        await context.Shell.OpenDocumentAsync(await context.CreateFileAsync("sample.toy", Text));
        var editor = Assert.IsType<EditorViewModel>(context.Shell.ActiveDocument);
        editor.State.CaretOffset = caret;

        return editor;
    }
}
