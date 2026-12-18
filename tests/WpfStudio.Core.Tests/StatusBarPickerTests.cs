using System.Text;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests;

/// <summary>The status bar's line ending and encoding pickers: finding, converting, reopening and saving.</summary>
public sealed class StatusBarPickerTests
{
    private static string DirectoryPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "WpfStudio.Core.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Theory]
    [InlineData("", LineEndingKind.None)]
    [InlineData("one line", LineEndingKind.None)]
    [InlineData("a\r\nb\r\n", LineEndingKind.CrLf)]
    [InlineData("a\nb\n", LineEndingKind.Lf)]
    [InlineData("a\rb", LineEndingKind.Cr)]
    [InlineData("a\r\nb\nc", LineEndingKind.Mixed)]
    [InlineData("a\n\r\nb", LineEndingKind.Mixed)]
    [InlineData("\r", LineEndingKind.Cr)]
    public void DetectNamesTheBreaksATextUses(string text, LineEndingKind expected) => Assert.Equal(expected, LineEndings.Detect(text));

    [Fact]
    public void CountTakesACarriageReturnBeforeALineFeedAsOneBreak()
    {
        var counts = LineEndings.Count("a\r\nb\nc\rd\r\n\n\r");
        Assert.Equal(new LineEndingCounts(2, 2, 2), counts);
        Assert.Equal(6, counts.Total);
        Assert.Equal("Mixed", LineEndings.Label(counts.Kind));
        Assert.Equal("CRLF", LineEndings.Label(LineEndingKind.CrLf));
        Assert.Equal("", LineEndings.Label(LineEndingKind.None));
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    [InlineData("\r")]
    public void ConvertMakesEveryBreakTheChosenOneAndLeavesTheRest(string newLine)
    {
        const string text = "first\r\nsecond\nthird\rfourth\r\n\r\nlast";
        var converted = LineEndings.Convert(text, newLine);

        Assert.Equal(string.Join(newLine, "first", "second", "third", "fourth", "", "last"), converted);
        Assert.Equal(newLine == "\r\n" ? LineEndingKind.CrLf : newLine == "\n" ? LineEndingKind.Lf : LineEndingKind.Cr, LineEndings.Detect(converted));
        Assert.Empty(LineEndings.Edits(converted, newLine));
    }

    [Fact]
    public void EditsTouchOnlyTheBreaksThatDiffer()
    {
        var edits = LineEndings.Edits("a\r\nb\nc\r\n", "\r\n");

        var edit = Assert.Single(edits);
        Assert.Equal(new TextReplacement(4, 1, "\r\n"), edit);
        Assert.Throws<ArgumentException>(() => LineEndings.Edits("a", "\t"));
    }

    [Fact]
    public void ConvertingALargeTextIsOneListOfEditsInOrder()
    {
        var text = string.Concat(Enumerable.Repeat("line\n", 50_000));
        var edits = LineEndings.Edits(text, "\r\n");

        Assert.Equal(50_000, edits.Count);
        Assert.True(edits.Zip(edits.Skip(1)).All(pair => pair.First.Start < pair.Second.Start));
        Assert.Equal(LineEndingKind.CrLf, LineEndings.Detect(LineEndings.Convert(text, "\r\n")));
    }

    [Fact]
    public void TheListOffersTheFixedEncodingsAndTheFileOwnWhenItIsAnother()
    {
        Assert.Equal(["UTF-8", "UTF-8 with BOM", "UTF-16 LE", "UTF-16 BE", "Windows-1252"], TextEncodings.Common.Select(choice => choice.Label));
        Assert.Same(TextEncodings.Common, TextEncodings.ChoicesFor(new UTF8Encoding(true)));
        Assert.Same(TextEncodings.Common, TextEncodings.ChoicesFor(Encoding.BigEndianUnicode));

        var utf32 = new UTF32Encoding(bigEndian: false, byteOrderMark: true);
        var choices = TextEncodings.ChoicesFor(utf32);
        Assert.Equal(6, choices.Count);
        Assert.Equal("UTF-32 LE", choices[^1].Label);
        Assert.Same(utf32, choices[^1].Encoding);
        Assert.Equal("Latin-1", TextEncodings.Label(Encoding.Latin1));
    }

    [Fact]
    public void SameComparesTheCodePageAndTheByteOrderMark()
    {
        Assert.True(TextEncodings.Same(new UTF8Encoding(false), TextEncodings.Utf8));
        Assert.False(TextEncodings.Same(new UTF8Encoding(true), TextEncodings.Utf8));
        Assert.True(TextEncodings.Same(Encoding.Unicode, TextEncodings.Utf16LittleEndian));
        Assert.False(TextEncodings.Same(Encoding.Unicode, TextEncodings.Utf16BigEndian));
    }

    [Fact]
    public void ByteOrderMarksAreRecognisedWithUtf32BeforeUtf16()
    {
        Assert.Equal(65001, TextEncodings.MarkedEncoding([0xEF, 0xBB, 0xBF, 0x41])!.CodePage);
        Assert.Equal(1200, TextEncodings.MarkedEncoding([0xFF, 0xFE, 0x41, 0x00])!.CodePage);
        Assert.Equal(1201, TextEncodings.MarkedEncoding([0xFE, 0xFF, 0x00, 0x41])!.CodePage);
        Assert.Equal(12000, TextEncodings.MarkedEncoding([0xFF, 0xFE, 0x00, 0x00])!.CodePage);
        Assert.Equal(12001, TextEncodings.MarkedEncoding([0x00, 0x00, 0xFE, 0xFF])!.CodePage);
        Assert.Null(TextEncodings.MarkedEncoding("plain"u8));
        Assert.Null(TextEncodings.MarkedEncoding([]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EachEncodingRoundTripsTextItCanHold(int index)
    {
        var choice = TextEncodings.Common[index];
        const string text = "// Café, naïve\r\nclass C { }\r\n";
        var (bytes, written) = TextEncoding.Encode(text, choice.Encoding);

        Assert.True(TextEncodings.Same(choice.Encoding, written));
        Assert.Equal(choice.Encoding.GetPreamble().Length > 0, TextEncodings.MarkedEncoding(bytes) is not null);
        var read = TextEncodings.Read(bytes, choice.Encoding);
        Assert.Equal(text, read.Text);
        Assert.True(read.RoundTrips);
        Assert.True(TextEncodings.Same(choice.Encoding, read.Encoding));
        // The encoding found by itself agrees for the marked ones and for UTF-8; a code page is only found when asked for.
        if (index < 4) Assert.True(TextEncodings.Same(choice.Encoding, TextEncoding.Decode(bytes).Encoding));
    }

    [Fact]
    public void ReadingInAnotherEncodingKeepsTheBytesAndSaysWhenTheyDoNotFit()
    {
        // "Müller" in Windows-1252: FC is not valid UTF-8.
        byte[] legacy = [.. "M"u8, 0xFC, .. "ller"u8];
        var asUtf8 = TextEncodings.Read(legacy, TextEncodings.Utf8);
        Assert.Contains('\uFFFD', asUtf8.Text);
        Assert.False(asUtf8.RoundTrips);

        var as1252 = TextEncodings.Read(legacy, TextEncodings.Windows1252);
        Assert.Equal("Müller", as1252.Text);
        Assert.True(as1252.RoundTrips);
        Assert.Equal(1252, as1252.Encoding.CodePage);

        // A file's own mark is not text, and is kept; reopening a marked file as plain UTF-8 still writes the mark back.
        byte[] marked = [0xEF, 0xBB, 0xBF, .. "x"u8];
        var reopened = TextEncodings.Read(marked, TextEncodings.Utf8);
        Assert.Equal("x", reopened.Text);
        Assert.Equal(3, reopened.Encoding.GetPreamble().Length);
        // Read as a code page, the same mark is three characters, as asked.
        Assert.Equal(4, TextEncodings.Read(marked, TextEncodings.Windows1252).Text.Length);
    }

    [Fact]
    public async Task ReopenReadsTheFileAgainInTheChosenEncodingAndSavingKeepsIt()
    {
        var directory = DirectoryPath();
        var path = Path.Combine(directory, "Legacy.txt");
        byte[] legacy = [.. "Gr"u8, 0xFC, .. "e\r\n"u8];
        await File.WriteAllBytesAsync(path, legacy);
        var store = new DocumentStore(directory);
        var document = await store.OpenAsync(path);

        Assert.True(await store.ReopenAsync(document, TextEncodings.Windows1252));

        Assert.Equal("Grüe\r\n", document.Content);
        Assert.Equal(1252, document.Encoding.CodePage);
        Assert.True(document.EncodingChosen);
        Assert.False(document.IsDirty);
        Assert.Equal(legacy, await File.ReadAllBytesAsync(path));

        // Save with encoding: the same text, written as UTF-16 with its mark.
        document.Encoding = TextEncodings.Utf16LittleEndian;
        await store.SaveAsync(document);
        var saved = await File.ReadAllBytesAsync(path);
        Assert.Equal([0xFF, 0xFE], saved[..2]);
        Assert.Equal("Grüe\r\n", Encoding.Unicode.GetString(saved, 2, saved.Length - 2));
        Assert.Equal(1200, document.Encoding.CodePage);
    }

    [Fact]
    public async Task ReopenInAnotherEncodingSaysTheEncodingAndTheTextChanged()
    {
        // Valid UTF-8, so every machine opens it as UTF-8. A file that is not opens in the machine's own code page, which on
        // Windows is often the very one chosen here, and then nothing changes.
        var directory = DirectoryPath();
        var path = Path.Combine(directory, "Utf8.txt");
        await File.WriteAllBytesAsync(path, "Grüe\r\n"u8.ToArray());
        var store = new DocumentStore(directory);
        var document = await store.OpenAsync(path);
        Assert.Equal(65001, document.Encoding.CodePage);
        var raised = new List<string?>();
        document.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        Assert.True(await store.ReopenAsync(document, TextEncodings.Windows1252));

        Assert.Equal(1252, document.Encoding.CodePage);
        Assert.Equal("GrÃ¼e\r\n", document.Content);
        Assert.Contains(nameof(DocumentState.Encoding), raised);
        Assert.Contains(nameof(DocumentState.Content), raised);
        Assert.False(document.IsDirty);
    }

    [Fact]
    public async Task ReopenInTheEncodingTheFileOpenedInChangesNothing()
    {
        var directory = DirectoryPath();
        var path = Path.Combine(directory, "Legacy.txt");
        byte[] legacy = [.. "Gr"u8, 0xFC, .. "e\r\n"u8];
        await File.WriteAllBytesAsync(path, legacy);
        var store = new DocumentStore(directory);
        var document = await store.OpenAsync(path);
        var opened = document.Encoding;
        var text = document.Content;
        var raised = new List<string?>();
        document.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        Assert.True(await store.ReopenAsync(document, opened));

        Assert.Equal(opened.CodePage, document.Encoding.CodePage);
        Assert.Equal(text, document.Content);
        Assert.DoesNotContain(nameof(DocumentState.Encoding), raised);
        Assert.DoesNotContain(nameof(DocumentState.Content), raised);
        Assert.True(document.EncodingChosen);
        Assert.False(document.IsDirty);
    }

    [Fact]
    public async Task ReopenSaysWhenBytesDoNotFitTheChosenEncoding()
    {
        var directory = DirectoryPath();
        var path = Path.Combine(directory, "Bytes.txt");
        await File.WriteAllBytesAsync(path, [.. "a"u8, 0xFF, .. "b"u8]);
        var store = new DocumentStore(directory);
        var document = await store.OpenAsync(path);

        Assert.False(await store.ReopenAsync(document, TextEncodings.Utf8));
        Assert.Contains('\uFFFD', document.Content);
        Assert.False(document.IsDirty);
    }
}
