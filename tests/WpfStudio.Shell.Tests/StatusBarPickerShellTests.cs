using System.Text;
using WpfStudio.Core.Text;

namespace WpfStudio.Shell.Tests;

/// <summary>The status bar's encoding and line ending pickers, through the shell and its one save path.</summary>
public sealed class StatusBarPickerShellTests
{
    [Fact]
    public async Task LineEndingsAreShownAndConvertedAsOneEdit()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("Mixed.txt", "a\r\nb\nc\r\n");
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;

        Assert.Equal(LineEndingKind.Mixed, editor.LineEndingKind);
        Assert.Equal("Mixed", editor.LineEndingLabel);
        Assert.Contains("2 CRLF, 1 LF", editor.LineEndingToolTip, StringComparison.Ordinal);

        editor.ConvertLineEndingsCommand.Execute("\n");

        Assert.Equal("a\nb\nc\n", editor.State.Content);
        Assert.Equal("LF", editor.LineEndingLabel);
        Assert.True(editor.State.IsDirty);
        // Saving keeps the converted breaks.
        await test.Shell.SaveCommand.ExecuteAsync(null);
        Assert.Equal("a\nb\nc\n", await File.ReadAllTextAsync(path));

        // The palette's command converts the active document.
        test.Shell.ConvertActiveLineEndingsCommand.Execute("\r\n");
        Assert.Equal("a\r\nb\r\nc\r\n", editor.State.Content);
        Assert.Equal("CRLF", editor.LineEndingLabel);
        Assert.Contains("CRLF", test.Shell.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLineEndingCountIsOnlyRefreshedWhenAsked()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("Unix.txt", "a\nb\n");
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        Assert.Equal("LF", editor.LineEndingLabel);

        // Typing does not count the breaks again; the status bar asks once typing pauses.
        editor.State.Content = "a\r\nb\n";
        Assert.Equal("LF", editor.LineEndingLabel);
        var raised = new List<string?>();
        editor.PropertyChanged += (_, args) => raised.Add(args.PropertyName);
        editor.RefreshLineEndings();
        Assert.Equal("Mixed", editor.LineEndingLabel);
        Assert.Contains(nameof(editor.LineEndingLabel), raised);
        raised.Clear();
        editor.RefreshLineEndings();
        Assert.Empty(raised);
    }

    [Fact]
    public async Task ReopenWithEncodingAsksBeforeDiscardingEditsAndReadsTheBytesAgain()
    {
        await using var test = new ShellTestContext();
        string path = Path.Combine(test.Root, "Legacy.txt");
        byte[] bytes = [.. "Gr"u8, 0xFC, .. "n\r\n"u8];
        await File.WriteAllBytesAsync(path, bytes);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "edited";
        var choice = TextEncodings.Common.Single(item => item.Label == "Windows-1252");

        test.Dialogs.Confirmations.Enqueue(false);
        await test.Shell.ReopenWithEncodingCommand.ExecuteAsync(choice);
        Assert.Equal("edited", editor.State.Content);

        test.Dialogs.Confirmations.Enqueue(true);
        await test.Shell.ReopenWithEncodingCommand.ExecuteAsync(choice);
        Assert.Equal("Grün\r\n", editor.State.Content);
        Assert.False(editor.State.IsDirty);
        Assert.Equal(1252, editor.State.Encoding.CodePage);
        Assert.StartsWith("Reopened Legacy.txt as Windows-1252", test.Shell.Status, StringComparison.Ordinal);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));

        // Bytes that are not UTF-8 are reported, not silently replaced on disk.
        await test.Shell.ReopenWithEncodingCommand.ExecuteAsync(TextEncodings.Common[0]);
        Assert.Contains("not valid UTF-8", test.Shell.Status, StringComparison.Ordinal);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task SaveWithEncodingWritesItAndKeepsItOverTheEditorConfigCharset()
    {
        await using var test = new ShellTestContext();
        await test.CreateFileAsync(".editorconfig", "root = true\n[*.txt]\ncharset = latin1\n");
        string path = await test.CreateFileAsync("Notes.txt", "a");
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "Grün";

        await test.Shell.SaveWithEncodingCommand.ExecuteAsync(TextEncodings.Common.Single(item => item.Label == "UTF-16 LE"));

        var saved = await File.ReadAllBytesAsync(path);
        Assert.Equal([0xFF, 0xFE], saved[..2]);
        Assert.Equal("Grün", Encoding.Unicode.GetString(saved, 2, saved.Length - 2));
        Assert.Equal("Saved Notes.txt as UTF-16 LE", test.Shell.Status);
        Assert.True(editor.State.EncodingChosen);

        // A plain save afterwards keeps the chosen encoding instead of the charset.
        editor.State.Content = "Grün!";
        await test.Shell.SaveCommand.ExecuteAsync(null);
        saved = await File.ReadAllBytesAsync(path);
        Assert.Equal([0xFF, 0xFE], saved[..2]);
        Assert.Equal(1200, editor.State.Encoding.CodePage);
    }

    [Fact]
    public async Task ACodePageThatCannotHoldTheTextSaysWhatItWasSavedAs()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("Marks.txt", "x");
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "Done \u2713";

        await test.Shell.SaveWithEncodingCommand.ExecuteAsync(TextEncodings.Common.Single(item => item.Label == "Windows-1252"));

        Assert.Equal("Marks.txt has characters Windows-1252 cannot store, so it was saved as UTF-8 with BOM instead.", test.Shell.Status);
        Assert.Equal([0xEF, 0xBB, 0xBF], (await File.ReadAllBytesAsync(path))[..3]);
        Assert.Equal("Done \u2713", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task ASaveThatDoesNotHappenLeavesTheEncodingAsItWas()
    {
        await using var test = new ShellTestContext();
        string path = await test.CreateFileAsync("Busy.txt", "a");
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.Content = "b";
        await File.WriteAllTextAsync(path, "changed outside");

        // The user keeps the outside change: nothing is written.
        test.Dialogs.Confirmations.Enqueue(false);
        await test.Shell.SaveWithEncodingCommand.ExecuteAsync(TextEncodings.Common.Single(item => item.Label == "UTF-16 BE"));

        Assert.Equal("changed outside", await File.ReadAllTextAsync(path));
        Assert.Equal(65001, editor.State.Encoding.CodePage);
        Assert.False(editor.State.EncodingChosen);
    }
}
