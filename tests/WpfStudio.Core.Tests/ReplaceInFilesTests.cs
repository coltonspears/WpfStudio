using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Search;

namespace WpfStudio.Core.Tests;

/// <summary>Replace in files: what replaces a match, which files a replace leaves alone, and that a written file keeps its encoding and line endings.</summary>
public sealed class ReplaceInFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wpfstudio-replace-" + Guid.NewGuid().ToString("N"));

    public ReplaceInFilesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private static FileReplacement? Replace(string text, string pattern, string replacement, bool useRegex = true, bool preserveCase = false, RegexOptions options = RegexOptions.None)
    {
        var regex = new Regex(pattern, options);
        var found = new FileMatches("a.cs", TextSearch.HashOf(text), TextSearch.FindIn("a.cs", text, regex));
        return TextReplace.Replace(found, text, new ReplaceRequest(regex, replacement, useRegex, preserveCase));
    }

    [Theory]
    [InlineData(@"(\w+)\.Count", "$1.Length", "a.Count + b.Count", "a.Length + b.Length")]
    [InlineData(@"(?<name>\w+)\.Count", "${name}.Length", "items.Count", "items.Length")]
    [InlineData(@"\d+", "$$0", "x = 12", "x = $0")]
    [InlineData(@"Count", "Length", "Count Count", "Length Length")]
    public void ARegularExpressionReplacementPutsInItsGroups(string pattern, string replacement, string text, string expected) =>
        Assert.Equal(expected, Replace(text, pattern, replacement)!.After);

    [Fact]
    public void PlainTextIsPutInAsTyped() =>
        Assert.Equal("a $1 b", Replace("a x b", Regex.Escape("x"), "$1", useRegex: false)!.After);

    [Theory]
    [InlineData("COUNT", "length", "LENGTH")]
    [InlineData("count", "Length", "length")]
    [InlineData("Count", "length", "Length")]
    [InlineData("CountOf", "lengthOf", "lengthOf")]
    [InlineData("_x", "Value", "value")]
    [InlineData("123", "abc", "abc")]
    public void PreservingCaseFollowsTheReplacedText(string model, string text, string expected) => Assert.Equal(expected, TextReplace.WithCaseOf(model, text));

    [Fact]
    public void PreserveCaseAppliesToEachMatch() =>
        Assert.Equal("LENGTH length Length", Replace("COUNT count Count", "count", "length", useRegex: false, preserveCase: true, options: RegexOptions.IgnoreCase)!.After);

    [Fact]
    public void OnlyTheChosenLinesAreReplaced()
    {
        const string text = "count\nkeep count\ncount\n";
        var regex = new Regex("count");
        var lines = TextSearch.FindIn("a.cs", text, regex);
        var found = new FileMatches("a.cs", TextSearch.HashOf(text), [lines[1]]);
        var result = TextReplace.Replace(found, text, new ReplaceRequest(regex, "total", false))!;
        Assert.Equal("count\nkeep total\ncount\n", result.After);
        Assert.Equal(1, result.Count);
    }

    [Fact]
    public void AFileThatChangedSinceTheSearchIsLeftAlone()
    {
        const string text = "int count;";
        var regex = new Regex("count");
        var found = new FileMatches("a.cs", TextSearch.HashOf(text), TextSearch.FindIn("a.cs", text, regex));
        Assert.Null(TextReplace.Replace(found, "int count; // edited", new ReplaceRequest(regex, "total", false)));
        // A line that is not what the search found is not touched even when the hash is not consulted.
        Assert.Empty(TextReplace.EditsFor("int other;", found.Lines, new ReplaceRequest(regex, "total", false)));
    }

    [Fact]
    public void LineEndingsAndTheRestOfTheTextStayAsTheyWere()
    {
        const string text = "first count\r\nsecond\r\n\tcount = count;\r\n";
        Assert.Equal("first total\r\nsecond\r\n\ttotal = total;\r\n", Replace(text, "count", "total", useRegex: false)!.After);
    }

    [Theory]
    [InlineData(@"App\obj\Debug\MainWindow.g.cs", true)]
    [InlineData(@"App\MainWindow.g.i.cs", true)]
    [InlineData(@"App\Properties\Resources.Designer.cs", true)]
    [InlineData(@"App/bin/Debug/app.json", true)]
    [InlineData(@"App/ViewModels/MainViewModel.cs", false)]
    [InlineData(@"App/objects/Thing.cs", false)]
    [InlineData(@"obj.cs", false)]
    public void GeneratedFilesAndBuildOutputAreNotReplacedIn(string relativePath, bool generated) =>
        Assert.Equal(generated, TextReplace.IsGenerated(relativePath));

    [Fact]
    public async Task AReplacedFileIsWrittenInItsOwnEncodingAndLineEndings()
    {
        var path = Path.Combine(_root, "Legacy.cs");
        await File.WriteAllTextAsync(path, "class Order\r\n{\r\n    int count;\r\n}\r\n", new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
        var store = new DocumentStore(_root);
        var document = await store.OpenAsync(path);
        var regex = new Regex("count");
        var found = new FileMatches(path, TextSearch.HashOf(document.Content), TextSearch.FindIn(path, document.Content, regex));
        var replacement = TextReplace.Replace(found, document.Content, new ReplaceRequest(regex, "total", false))!;

        // The steps Replace all takes after the review: one transaction over the buffers, then an atomic save.
        await new WorkspaceEditTransaction(store).ApplyAsync([new FileChange(path, replacement.Before, replacement.After, "1 replacement")]);
        await store.SaveAsync(document);

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal([0xFF, 0xFE], bytes[..2]);
        Assert.Equal("class Order\r\n{\r\n    int total;\r\n}\r\n", Encoding.Unicode.GetString(bytes[2..]));
    }

    [Fact]
    public async Task ABufferEditedAfterTheReviewIsNotOverwritten()
    {
        var path = Path.Combine(_root, "Open.cs");
        await File.WriteAllTextAsync(path, "int count;");
        var store = new DocumentStore(_root);
        var document = await store.OpenAsync(path);
        var change = new FileChange(path, document.Content, "int total;", "1 replacement");
        document.Content = "int count; // typed while the review was open";
        await Assert.ThrowsAsync<InvalidOperationException>(() => new WorkspaceEditTransaction(store).ApplyAsync([change]));
        Assert.Equal("int count; // typed while the review was open", document.Content);
    }

    [Fact]
    public void TheReviewSaysFilesThatAreNotOpenAreSavedAtOnce()
    {
        Assert.Null(TextReplace.SavedAtOnceNote(0));
        Assert.Equal("1 file that is not open is saved to disk at once. Undo last workspace edit does not bring them back: use Git, or replace back.",
            TextReplace.SavedAtOnceNote(1));
        Assert.StartsWith("12 files that are not open are saved to disk at once.", TextReplace.SavedAtOnceNote(12));
    }
}
