using System.Text;
using WpfStudio.Core.Text;
using WpfStudio.Core.Text.Compare;

namespace WpfStudio.Core.Tests;

/// <summary>
/// Preparing two texts for the diff view. Every file here is written as explicit bytes, so neither the machine's code page nor
/// its newline decides what a test reads.
/// </summary>
public sealed class CompareInputTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "WpfStudio-Compare-" + Guid.NewGuid().ToString("N"));

    public CompareInputTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Utf8(string text, bool mark = false) => [.. (mark ? new UTF8Encoding(true).GetPreamble() : []), .. new UTF8Encoding(false).GetBytes(text)];

    [Theory]
    [InlineData("one line", CompareLineEndings.None)]
    [InlineData("", CompareLineEndings.None)]
    [InlineData("a\r\nb\r\n", CompareLineEndings.CrLf)]
    [InlineData("a\nb", CompareLineEndings.Lf)]
    [InlineData("a\rb\r", CompareLineEndings.Cr)]
    [InlineData("a\r\nb\nc", CompareLineEndings.Mixed)]
    [InlineData("a\rb\r\n", CompareLineEndings.Mixed)]
    [InlineData("\r\n", CompareLineEndings.CrLf)]
    public void LineEndingsAreNamedByTheBreaksTheTextUses(string text, CompareLineEndings expected) =>
        Assert.Equal(expected, CompareInput.LineEndingsOf(text));

    [Fact]
    public void ShownLineEndingsMarkEachBreakSoTheyCanDiffer()
    {
        Assert.Equal("a␍␊\nb␊\nc␍\nd", CompareInput.ShowLineEndings("a\r\nb\nc\rd"));
        Assert.Equal("", CompareInput.ShowLineEndings(""));
        // The marks make lines that differ only in their break differ for the diff, which otherwise ignores breaks.
        var diff = TextDiff.Compute(CompareInput.ShowLineEndings("a\r\nb\r\n"), CompareInput.ShowLineEndings("a\nb\n"));
        Assert.Equal(2, diff.Rows.Count(row => row.Kind == DiffRowKind.Modified));
        Assert.True(TextDiff.Compute("a\r\nb\r\n", "a\nb\n").IsIdentical);
    }

    [Fact]
    public void AFileIsReadAsTheEditorDecodesItWithItsEncodingAndLineEndings()
    {
        var marked = CompareInput.ReadFile(Write("Marked.cs", Utf8("class A\r\n{\r\n}\r\n", mark: true)), allowLarge: false);
        Assert.Equal(CompareProblem.None, marked.Problem);
        Assert.Equal("class A\r\n{\r\n}\r\n", marked.Content!.Text);
        Assert.Equal(("UTF-8 BOM", CompareLineEndings.CrLf), (marked.Content.EncodingLabel, marked.Content.LineEndings));

        var plain = CompareInput.ReadFile(Write("Plain.cs", Utf8("class A\n{\n}\n")), allowLarge: false);
        Assert.Equal(("UTF-8", CompareLineEndings.Lf), (plain.Content!.EncodingLabel, plain.Content.LineEndings));
        Assert.Equal("Plain.cs  ·  UTF-8  ·  LF", CompareLabels.Side("Plain.cs", plain.Content));

        var unicode = CompareInput.ReadFile(Write("Wide.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("wide\r\n")]), allowLarge: false);
        Assert.Equal("wide\r\n", unicode.Content!.Text);
        Assert.Equal("UTF-16", unicode.Content.EncodingLabel);
    }

    // UTF-32 text is mostly zero bytes, and the big-endian mark itself begins with two: neither makes the file binary.
    [Theory]
    [InlineData(false, "UTF-32")]
    [InlineData(true, "UTF-32BE")]
    public void Utf32FilesWithAMarkAreTextLikeInTheEditor(bool bigEndian, string label)
    {
        var encoding = new UTF32Encoding(bigEndian, byteOrderMark: true);
        var read = CompareInput.ReadFile(Write("Wide32.txt", [.. encoding.GetPreamble(), .. encoding.GetBytes("wide\r\ntext\r\n")]), allowLarge: false);

        Assert.Equal(CompareProblem.None, read.Problem);
        Assert.Equal("wide\r\ntext\r\n", read.Content!.Text);
        Assert.Equal((label, CompareLineEndings.CrLf), (read.Content.EncodingLabel, read.Content.LineEndings));
    }

    [Fact]
    public void BinaryFilesAreRefusedWithAClearMessage()
    {
        var read = CompareInput.ReadFile(Write("Logo.png", [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x0D, 0x0A]), allowLarge: true);
        Assert.False(read.IsReadable);
        Assert.Equal(CompareProblem.Binary, read.Problem);
        Assert.Equal("Logo.png is a binary file. Only text files can be compared.", read.Message);
    }

    [Fact]
    public void LargeFilesWaitForConsentAndMissingFilesSaySo()
    {
        var path = Write("Big.txt", Utf8(new string('x', 3000) + "\n"));
        var held = CompareInput.ReadFile(path, allowLarge: false, askAbove: 1024);
        Assert.Equal(CompareProblem.Large, held.Problem);
        Assert.Equal("Big.txt is 3 KB. Comparing a file this large can take a while.", held.Message);
        Assert.Equal(3001, held.Length);
        Assert.Equal(CompareProblem.None, CompareInput.ReadFile(path, allowLarge: true, askAbove: 1024).Problem);

        var missing = CompareInput.ReadFile(Path.Combine(_folder, "Gone.cs"), allowLarge: true);
        Assert.Equal(CompareProblem.Missing, missing.Problem);
        Assert.StartsWith("Gone.cs is not on disk any more", missing.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1L, "1 KB")]
    [InlineData(1536L, "2 KB")]
    [InlineData(2L * 1024 * 1024, "2 MB")]
    [InlineData(5L * 1024 * 1024 / 2, "2.5 MB")]
    public void SizesReadTheSameInEveryCulture(long bytes, string expected)
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        try
        {
            // A culture that writes a decimal comma must not change the message.
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal(expected, CompareInput.Size(bytes));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }

    [Fact]
    public void ALineEndingOnlyDifferenceIsReportedAsSuchNotAsIdentical()
    {
        var verdict = CompareVerdict.Judge(CompareContent.FromText("a\r\nb\r\n"), CompareContent.FromText("a\nb\n"));
        Assert.Equal(CompareVerdictKind.LineEndingsOnly, verdict.Kind);
        Assert.Equal("Only line endings differ (CRLF on the left, LF on the right). Turn off Ignore line endings to see them on each line.", verdict.Note);
        Assert.Equal("Only line endings differ (CRLF on the left, LF on the right).", CompareVerdict.Judge(CompareContent.FromText("a\r\nb\r\n"), CompareContent.FromText("a\nb\n"), ignoreLineEndings: false).Note);
    }

    [Fact]
    public void OtherDifferencesTheDiffDoesNotShowAreNamed()
    {
        Assert.Equal(CompareVerdictKind.Identical, CompareVerdict.Judge(CompareContent.FromText("a\n"), CompareContent.FromText("a\n")).Kind);
        var final = CompareVerdict.Judge(CompareContent.FromText("a\nb"), CompareContent.FromText("a\nb\n"));
        Assert.Equal(CompareVerdictKind.FinalLineBreakOnly, final.Kind);
        Assert.Equal("Only the end differs: the right side ends with a line break and the left side does not.", final.Note);
        Assert.Equal(CompareVerdictKind.FinalLineBreakOnly, CompareVerdict.Judge(CompareContent.FromText("a\r\n"), CompareContent.FromText("a")).Kind);
        var encoding = CompareVerdict.Judge(CompareContent.FromText("a\n", new UTF8Encoding(true)), CompareContent.FromText("a\n", new UTF8Encoding(false)));
        Assert.Equal(CompareVerdictKind.EncodingOnly, encoding.Kind);
        Assert.Equal("The text is the same; only the encoding differs: UTF-8 BOM on the left, UTF-8 on the right.", encoding.Note);
        // The clipboard has no encoding, so text equal to a file's is simply identical.
        Assert.Equal(CompareVerdictKind.Identical, CompareVerdict.Judge(CompareContent.FromText("a\n"), CompareContent.FromText("a\n", new UTF8Encoding(true))).Kind);
        var different = CompareVerdict.Judge(CompareContent.FromText("a\n"), CompareContent.FromText("b\n"));
        Assert.Equal((CompareVerdictKind.Different, ""), (different.Kind, different.Note));
    }

    [Fact]
    public void LabelsNameTheSideThenHowItIsStored()
    {
        Assert.Equal("Clipboard  ·  CRLF", CompareLabels.Side("Clipboard", CompareContent.FromText("a\r\nb")));
        Assert.Equal("Clipboard", CompareLabels.Side("Clipboard", CompareContent.FromText("one line")));
        Assert.Equal("Clipboard", CompareLabels.Side("Clipboard", null));
        Assert.Equal("App.xaml ↔ Clipboard", CompareLabels.Title("App.xaml", "Clipboard"));
    }
}
