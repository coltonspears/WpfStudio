using System.Windows.Documents;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor.Grammars;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests.Languages;

/// <summary>
/// Files whose colors, comments and brackets an extension describes.
/// </summary>
public sealed class GrammarEditorTests
{
    private const string Text = "let a = 1 /* b\nc */ \"d\"";

    [Fact]
    public Task Colors() => WithEditorAsync("a.small", Text, (editor, file) =>
    {
        Assert.Equal(("Small", "Small"), (file.LanguageLabel, file.KindLabel));
        using var highlighter = editor.SyntaxHighlighting.Highlight(editor.Document);

        Assert.Equal(["let SyntaxKeyword", "1 SyntaxNumber", "/* b SyntaxComment"], ColorsOf(highlighter, 1));
        Assert.Equal(["c */ SyntaxComment", "\"d\" SyntaxString"], ColorsOf(highlighter, 2));
    });

    [Fact]
    public Task LinesBelowFollowAChange() => WithEditorAsync("a.small", "let a\n1\n2\n3", (editor, _) =>
    {
        using var highlighter = editor.SyntaxHighlighting.Highlight(editor.Document);
        var changed = new List<int>();
        highlighter.HighlightingStateChanged += (first, _) => changed.Add(first);
        Assert.Equal(["3 SyntaxNumber"], ColorsOf(highlighter, 4));
        Assert.Empty(changed);

        editor.Document.Insert(0, "/*");
        Assert.Equal(["/*let a SyntaxComment"], ColorsOf(highlighter, 1));
        Assert.Equal([2], changed);
        Assert.Equal(["3 SyntaxComment"], ColorsOf(highlighter, 4));

        // The comment ends above the last line now, which means the same as before for the line below.
        editor.Document.Insert(editor.Document.GetLineByNumber(2).EndOffset, "*/\n4");
        changed.Clear();
        Assert.Equal(["1*/ SyntaxComment"], ColorsOf(highlighter, 2));
        Assert.Equal(["4 SyntaxNumber"], ColorsOf(highlighter, 3));
        Assert.Equal(["3 SyntaxNumber"], ColorsOf(highlighter, 5));
    });

    [Fact]
    public Task FarDownTheColorsComeLater() => WithEditorAsync("a.small", "/*" + new string('\n', 2000) + "let", async (editor, _) =>
    {
        using var highlighter = editor.SyntaxHighlighting.Highlight(editor.Document);
        var redrawn = new TaskCompletionSource<int>();
        highlighter.HighlightingStateChanged += (_, last) => redrawn.TrySetResult(last);
        Assert.Equal(["let SyntaxKeyword"], ColorsOf(highlighter, 2001));

        Assert.Equal(2001, await redrawn.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(["let SyntaxComment"], ColorsOf(highlighter, 2001));
    });

    [Fact]
    public Task Typing() => WithEditorAsync("a.small", "if ", (editor, _) =>
    {
        editor.CaretOffset = 3;
        editor.TextArea.PerformTextInput("{");
        Assert.Equal("if {}", editor.Text);
        editor.TextArea.PerformTextInput("\n");
        Assert.Equal("if {\n    \n}", editor.Text.ReplaceLineEndings("\n"));
        editor.TextArea.PerformTextInput("\"");
        Assert.Equal("if {\n    \"\"\n}", editor.Text.ReplaceLineEndings("\n"));
        EditingCommands.Backspace.Execute(null, editor.TextArea);
        Assert.Equal("if {\n    \n}", editor.Text.ReplaceLineEndings("\n"));
        editor.TextArea.PerformTextInput("/* ");
        editor.TextArea.PerformTextInput("\"");
        Assert.Equal("if {\n    /* \"\n}", editor.Text.ReplaceLineEndings("\n"));

        editor.Select(0, 2);
        editor.TextArea.PerformTextInput("\"");
        Assert.StartsWith("\"if\" {", editor.Text, StringComparison.Ordinal);
    });

    [Fact]
    public Task Comments() => WithEditorAsync("a.small", "a\n  b", (editor, _) =>
    {
        editor.SelectAll();
        Assert.True(editor.ToggleComment());
        Assert.Equal("// a\n//   b", editor.Text.ReplaceLineEndings("\n"));
        Assert.True(editor.ToggleComment());
        Assert.Equal("a\n  b", editor.Text.ReplaceLineEndings("\n"));
        Assert.True(editor.SetLineComments(comment: true));
        Assert.Equal("// a\n//   b", editor.Text.ReplaceLineEndings("\n"));
    });

    [Fact]
    public Task OpenFilesAreColoredWhenTheLanguageComes() => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        var messenger = new WeakReferenceMessenger();
        using var file = Create("a.small", Text, workspace, new CodeHelp(new Lazy<CodeHelpers>(CodeHelpers.None), messenger));
        var editor = new EditorSurface { ViewModel = file };
        var window = new System.Windows.Window { Content = editor, Left = -3000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Null(editor.SyntaxHighlighting);
        Assert.Equal("Plain text", file.LanguageLabel);

        using var files = await GrammarFiles.OfferAsync();
        var changed = new List<string?>();
        file.PropertyChanged += (_, change) => changed.Add(change.PropertyName);
        messenger.Send(new FileTypesChangedMessage());

        Assert.Equal("source.small", editor.SyntaxHighlighting?.Name);
        Assert.Contains(nameof(EditorViewModel.LanguageLabel), changed);
        window.Close();
    });

    private static IReadOnlyList<string> ColorsOf(IHighlighter highlighter, int line) =>
        [.. highlighter.HighlightLine(line).Sections.Select(section => $"{highlighter.Document.GetText(section)} {section.Color.Foreground}")];

    private static Task WithEditorAsync(string name, string text, Action<EditorSurface, EditorViewModel> test) => WithEditorAsync(name, text, (editor, file) =>
    {
        test(editor, file);

        return Task.CompletedTask;
    });

    private static Task WithEditorAsync(string name, string text, Func<EditorSurface, EditorViewModel, Task> test) => OnDispatcherAsync(async () =>
    {
        using var files = await GrammarFiles.OfferAsync();
        await using var workspace = new WorkspaceClient();
        using var file = Create(name, text, workspace);
        await test(new EditorSurface { ViewModel = file }, file);
    });

    private static EditorViewModel Create(string name, string text, WorkspaceClient workspace, CodeHelp? help = null)
    {
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), name), text);

        return new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { })
        {
            Preferences = new EditorPreferences(new FontCatalog()),
            CodeHelp = help
        };
    }
}
