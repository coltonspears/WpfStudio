using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;
using WpfStudio.Core.Text.MultiCaret;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>Several carets through a real editor control: typed text, keys and commands reach every caret, and anything else goes back to one.</summary>
public sealed class MultiCaretEditorTests
{
    private const ModifierKeys ShiftAlt = ModifierKeys.Shift | ModifierKeys.Alt;

    private static string Text(EditorSurface editor) => editor.Text.Replace("\r\n", "\n");

    /// <summary>Text arrives as the keyboard delivers it: the tunnelling preview first, then, unless that was handled, the text input itself.</summary>
    private static void Type(EditorSurface editor, string text)
    {
        var args = new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, editor.TextArea, text)) { RoutedEvent = UIElement.PreviewTextInputEvent };
        editor.TextArea.RaiseEvent(args);
        if (args.Handled) return;
        args.RoutedEvent = UIElement.TextInputEvent;
        editor.TextArea.RaiseEvent(args);
    }

    /// <summary>
    /// Carets at every | of <paramref name="source"/>; the first is the editor's own. The editor is shown, off screen, so that it
    /// has its template: keys and commands aimed at the text area reach the editor around it only through it.
    /// </summary>
    private static Task WithEditorAsync(string name, string source, Func<EditorSurface, EditorViewModel, MultiCaretLayer, Task> test) => OnDispatcherAsync(async () =>
    {
        await using var workspace = new WorkspaceClient();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), name), source.Replace("|", ""));
        var preferences = new EditorPreferences(new FontCatalog());
        using var model = new EditorViewModel(state, workspace, new XamlCompletionService(), new InlineDispatcher(), _ => { }) { Preferences = preferences };
        var editor = new EditorSurface { ViewModel = model };
        var window = new Window { Content = editor, Width = 420, Height = 340, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -4000, Top = -4000 };
        window.Show();
        try
        {
            window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            var layer = MultiCaretLayer.Of(editor);
            var carets = new List<int>();
            for (int i = source.IndexOf('|'); i >= 0; i = source.IndexOf('|', i + 1)) carets.Add(i - carets.Count);
            if (carets.Count > 0) editor.CaretOffset = carets[0];
            foreach (int caret in carets.Skip(1)) layer.Toggle(caret);
            Assert.Equal(Math.Max(1, carets.Count), layer.Count);
            await test(editor, model, layer);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task TypingAtThreeCaretsIsOneUndoStep() => WithEditorAsync("Three.txt", "one|\ntwo|\nthree|", (editor, model, layer) =>
    {
        Assert.Equal("3 carets", model.LanguageStatus);
        Type(editor, "!");
        Assert.Equal("one!\ntwo!\nthree!", Text(editor));
        Assert.Equal("one!\ntwo!\nthree!", model.State.Content.Replace("\r\n", "\n"));
        Assert.Equal([4, 9, 16], layer.Carets.Ranges.Select(range => range.Caret));
        Type(editor, "?");
        Assert.Equal("one!?\ntwo!?\nthree!?", Text(editor));

        editor.Undo();
        Assert.Equal("one!\ntwo!\nthree!", Text(editor));
        // Undo is not this feature's edit: it leaves one caret.
        Assert.Equal(1, layer.Count);
        Assert.Equal("", model.LanguageStatus);
        editor.Undo();
        Assert.Equal("one\ntwo\nthree", Text(editor));
        return Task.CompletedTask;
    });

    [Fact]
    public Task KeysAndEditingCommandsReachEveryCaret() => WithEditorAsync("Keys.txt", "|ab\n|cd\n|ef", (editor, _, layer) =>
    {
        EditingCommands.MoveRightByCharacter.Execute(null, editor.TextArea);
        EditingCommands.SelectRightByCharacter.Execute(null, editor.TextArea);
        Assert.Equal([2, 5, 8], layer.Carets.Ranges.Select(range => range.Caret));
        EditingCommands.Backspace.Execute(null, editor.TextArea);
        Assert.Equal("a\nc\ne", Text(editor));
        EditingCommands.EnterParagraphBreak.Execute(null, editor.TextArea);
        Assert.Equal("a\n\nc\n\ne\n", Text(editor));
        Assert.Equal(3, layer.Count);
        EditingCommands.Delete.Execute(null, editor.TextArea);
        Assert.Equal("a\nc\ne\n", Text(editor));
        Assert.True(layer.HandleKey(Key.Tab, ModifierKeys.None));
        Assert.Equal("a\n    c\n    e\n    ", Text(editor));
        return Task.CompletedTask;
    });

    [Fact]
    public Task NextOccurrenceTwiceThenTypingRenamesBoth() => WithEditorAsync("Next.txt", "int i|d = id + idle + Id;", (editor, model, layer) =>
    {
        Assert.True(layer.HandleKey(Key.OemPeriod, ShiftAlt));
        Assert.Equal("id", editor.SelectedText); // the first press selects the word
        Assert.Equal(1, layer.Count);
        Assert.True(layer.HandleKey(Key.OemPeriod, ShiftAlt));
        Assert.Equal(2, layer.Count);
        // Whole words of the same case only: "idle" and "Id" are left alone.
        Assert.True(layer.HandleKey(Key.OemPeriod, ShiftAlt));
        Assert.Equal(2, layer.Count);
        Assert.Equal("No other occurrence", model.LanguageStatus);
        Type(editor, "n");
        Assert.Equal("int n = n + idle + Id;", Text(editor));
        Assert.True(layer.HandleKey(Key.OemComma, ShiftAlt)); // the caret added last goes
        Assert.Equal(1, layer.Count);
        Assert.Equal(5, editor.CaretOffset);
        return Task.CompletedTask;
    });

    [Fact]
    public Task EveryOccurrenceFromTheMenuGetsACaret() => WithEditorAsync("All.txt", "var total = 0;\ntotal += 1;\nreturn tot|al;", (editor, model, layer) =>
    {
        Assert.True(model.RequestCarets(MultiCaretCommand.SelectAllOccurrences));
        Assert.Equal(3, layer.Count);
        Assert.Equal("3 carets", model.LanguageStatus);
        // The occurrence the caret was in stays the editor's own caret and selection.
        Assert.Equal("total", editor.SelectedText);
        Assert.Equal("var total = 0;\ntotal += 1;\nreturn ".Length, editor.SelectionStart);
        Type(editor, "sum");
        Assert.Equal("var sum = 0;\nsum += 1;\nreturn sum;", Text(editor));
        Assert.True(model.RequestCarets(MultiCaretCommand.SingleCaret));
        Assert.Equal(1, layer.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task PasteSplitsMatchingLinesAndCopyJoinsSelections() => WithEditorAsync("Paste.txt", "a |\nb |\nc |", (editor, _, layer) =>
    {
        var clipboard = new MultiCaretClipboard { Text = "one\r\ntwo\r\nthree" };
        layer.Clipboard = clipboard;
        ApplicationCommands.Paste.Execute(null, editor.TextArea);
        Assert.Equal("a one\nb two\nc three", Text(editor));
        Assert.Equal(3, layer.Count);

        EditingCommands.SelectLeftByWord.Execute(null, editor.TextArea);
        ApplicationCommands.Copy.Execute(null, editor.TextArea);
        Assert.Equal("one\ntwo\nthree", clipboard.Text.Replace("\r\n", "\n"));
        ApplicationCommands.Cut.Execute(null, editor.TextArea);
        Assert.Equal("a \nb \nc ", Text(editor));

        clipboard.Text = "x";
        ApplicationCommands.Paste.Execute(null, editor.TextArea);
        Assert.Equal("a x\nb x\nc x", Text(editor));
        return Task.CompletedTask;
    });

    [Fact]
    public Task CaretsAreAddedAboveAndBelowAtTheSameColumn() => WithEditorAsync("Column.txt", "abcdef\nab\nabc|def\nabcdef", (editor, _, layer) =>
    {
        Assert.True(layer.HandleKey(Key.Up, ModifierKeys.Control | ModifierKeys.Alt));
        Assert.True(layer.HandleKey(Key.Up, ModifierKeys.Control | ModifierKeys.Alt));
        Assert.True(layer.HandleKey(Key.Down, ModifierKeys.Control | ModifierKeys.Alt));
        Assert.Equal(4, layer.Count);
        Type(editor, "|");
        Assert.Equal("ab|cdef\nab|\nabc|def\nabc|def", Text(editor)); // the short line takes it at its end; the column follows the topmost caret
        return Task.CompletedTask;
    });

    [Fact]
    public Task EscapeReturnsToTheEditorsOwnCaretBeforeAnythingElse() => WithEditorAsync("Escape.txt", "al|pha\nbe|ta\nga|mma", async (editor, _, layer) =>
    {
        await Dispatcher.Yield(DispatcherPriority.ContextIdle); // the other carets are drawn
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(editor)!, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        editor.TextArea.RaiseEvent(escape);
        Assert.True(escape.Handled);
        Assert.Equal(1, layer.Count);
        Assert.Equal(2, editor.CaretOffset);
        // With one caret Esc is the editor's again.
        escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(editor)!, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        editor.TextArea.RaiseEvent(escape);
        Assert.False(escape.Handled);
    });

    [Fact]
    public Task CompletionPairingAndSnippetsStayOutWhileThereAreTwoCarets() => WithEditorAsync("Assist.cs", "class C\n{\n    void M() { Run|; Stop|; }\n}", (editor, _, layer) =>
    {
        int entering = 0;
        editor.TextArea.TextEntering += (_, _) => entering++;
        Type(editor, "(");
        Type(editor, ".");
        Assert.Equal(0, entering); // completion and typing assistance never saw the keys
        Assert.Contains("Run(.; Stop(.;", Text(editor)); // no closing bracket was paired
        Assert.False(editor.SignatureHelp.IsOpen);
        Assert.False(editor.LineSuggestion.IsVisible);
        Assert.True(layer.HandleKey(Key.Space, ModifierKeys.Control)); // Ctrl+Space asks for nothing

        Assert.True(layer.HandleKey(Key.Escape, ModifierKeys.None));
        Type(editor, "(");
        Assert.Equal(1, entering); // with one caret the editor's own typing is back
        Assert.Contains("Run(.(", Text(editor));
        Assert.Contains("Stop(.;", Text(editor));
        return Task.CompletedTask;
    });

    [Fact]
    public Task AFormatEditOrAReloadReturnsToOneCaret() => WithEditorAsync("Format.txt", "int a|=1;\nint b|=2;", (editor, model, layer) =>
    {
        Assert.True(model.ApplyReplacements!([new TextReplacement(5, 0, " "), new TextReplacement(6, 0, " ")]));
        Assert.Equal("int a = 1;\nint b=2;", Text(editor));
        Assert.Equal(1, layer.Count);

        layer.Toggle(editor.Text.IndexOf('b', StringComparison.Ordinal) + 1);
        Assert.Equal(2, layer.Count);
        model.State.Content = "int a = 1;\nint b = 2;"; // as a reload from disk or a whole-document format sets it
        Assert.Equal(1, layer.Count);
        Assert.Equal("int a = 1;\nint b = 2;", Text(editor));
        return Task.CompletedTask;
    });

    [Fact]
    public Task CtrlAltClickOnACaretRemovesIt() => WithEditorAsync("Toggle.txt", "a|bc|d|", (editor, model, layer) =>
    {
        layer.Toggle(3);
        Assert.Equal(2, layer.Count);
        Assert.Equal("2 carets", model.LanguageStatus);
        layer.Toggle(4);
        Assert.Equal(1, layer.Count);
        Assert.Equal("", model.LanguageStatus);
        Assert.Equal(1, editor.CaretOffset);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AddingACaretEndsACompletionStillBeingAccepted() => WithEditorAsync("Accept.cs", "Con|\nConsole", async (editor, model, layer) =>
    {
        var response = new TaskCompletionSource<(long, TextEdit)>(TaskCreationOptions.RunContinuationsAsynchronously);
        long version = model.State.Version;
        Task commit = editor.CommitCompletionAsync(_ => response.Task, "(");
        layer.Execute(MultiCaretCommand.AddCaretBelow);
        // The held punctuation went in at the one caret before the second was added below it. It is typed back as typed
        // input, so the editor closes the bracket as it does for a bracket typed by hand.
        Assert.Equal("Con()\nConsole", Text(editor));
        Assert.Equal(2, layer.Count);
        response.SetResult((version, new TextEdit(0, 3, "Console.WriteLine")));
        await commit;
        // The entry itself is never inserted, and the second caret is in the first one's column on the line below.
        Assert.Equal("Con()\nConsole", Text(editor));
        Assert.Equal(2, layer.Count);
        Assert.Equal([4, "Con()\n".Length + 4], layer.Carets.Ranges.Select(range => range.Caret));
    });

    private sealed class MultiCaretClipboard : IClipboardService
    {
        public string Text { get; set; } = "";

        public bool TrySetText(string text)
        {
            Text = text;
            return true;
        }

        public string? TryGetText() => Text;
    }

    private static Task OnDispatcherAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await action();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
