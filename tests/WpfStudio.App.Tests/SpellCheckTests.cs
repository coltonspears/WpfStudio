using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.Core;

namespace WpfStudio.App.Tests;

/// <summary>Against the dictionaries of the Windows the tests run on; one without any underlines nothing.</summary>
public sealed class SpellCheckTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-Spelling-" + Guid.NewGuid().ToString("N"));

    private SpellChecker Checker() => new(Options.Create(new StudioPaths { DataDirectory = _directory }));

    [Fact]
    public async Task WordsNoDictionaryKnowsAreFoundUntilTheyJoinTheUsersList()
    {
        const string code = "// The colour of the recieved text, in either speling.\nclass Sample;\n";
        var checker = Checker();
        if (!await HasEnglishAsync(checker)) return;
        var unknown = await checker.FindUnknownAsync(code, ".cs", default);
        Assert.Equal(["recieved", "speling"], unknown.Select(word => word.Text));
        Assert.Equal(code.IndexOf("speling", StringComparison.Ordinal), unknown[1].Offset);
        Assert.Contains("received", await checker.SuggestAsync("recieved"));

        int changes = 0;
        checker.OwnWordsChanged += () => changes++;
        await checker.AddAsync("speling");
        Assert.Equal(1, changes);
        Assert.Equal(["recieved"], (await checker.FindUnknownAsync(code, ".cs", default)).Select(word => word.Text));
        // The list is there the next time.
        Assert.Equal(["recieved"], (await Checker().FindUnknownAsync(code, ".cs", default)).Select(word => word.Text));
    }

    [Fact]
    public Task TheEditorUnderlinesThemWhileTheSettingIsOn() => WpfTest.RunAsync(async () =>
    {
        var checker = Checker();
        var preferences = new EditorPreferences(new FontCatalog(), checker);
        if (await HasEnglishAsync(checker)) await EditorTest.InEditorAsync("Sample.md", "Some recieved text", editor => VerifyAsync(editor, preferences), preferences);
    });

    private static async Task VerifyAsync(EditorSurface editor, EditorPreferences preferences)
    {
        Assert.Null(editor.Spelling.At(7));

        preferences.CheckSpelling = true;
        await EditorTest.UntilAsync(() => editor.Spelling.At(7) is not null);
        Assert.Equal((5, "recieved"), editor.Spelling.At(7));
        Assert.Null(editor.Spelling.At(2));

        // It moves with the text, and an edit in it is checked again.
        editor.Document.Insert(0, "Now: ");
        Assert.Equal((10, "recieved"), editor.Spelling.At(10));
        editor.Document.Replace(10, 8, "received");
        Assert.Null(editor.Spelling.At(12));

        editor.Document.Insert(editor.Document.TextLength, " agian");
        await EditorTest.UntilAsync(() => editor.Spelling.At(editor.Document.TextLength) is not null);
        preferences.CheckSpelling = false;
        Assert.Null(editor.Spelling.At(editor.Document.TextLength));
    }

    private static async Task<bool> HasEnglishAsync(SpellChecker checker)
    {
        try
        {
            return (await checker.SuggestAsync("recieve")).Count > 0;
        }
        catch (COMException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
