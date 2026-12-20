using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Tests.Typing.Oracles;
using WpfStudio.Core.Text;
using Xunit.Abstractions;

namespace WpfStudio.Core.Tests.Typing;

/// <summary>
/// What the parts of a keystroke that are not WPF cost, typing 200 characters one at a time in the middle of a
/// 20,000-line C# file and of a 5,000-line XAML file: the bytes allocated and, where the work is a scan, the characters
/// handed to it. Each part is measured as it was (the oracles) and as it is, and the assertions are ceilings on the
/// new figures, never times. The table each test writes is the one in VALIDATION.md.
/// </summary>
public sealed class TypingPathMeasurementTests(ITestOutputHelper output)
{
    private const int Keystrokes = TypingWorkload.Keystrokes;

    private void Row(string part, long before, long after, string unit = "B per keystroke") =>
        output.WriteLine($"| {part} | {before:N0} | {after:N0} | {unit} |");

    private static List<(string Before, string After, int Caret, char Typed)> CSharpKeystrokes()
    {
        var text = TypingWorkload.CSharp;
        var keystrokes = new List<(string, string, int, char)>(Keystrokes);
        TypingWorkload.Replay(text, TypingWorkload.MiddleAfter(text, "label += i.ToString() + \";\";"), TypingWorkload.Typing(), (before, after, caret, typed) => keystrokes.Add((before, after, caret, typed)));
        return keystrokes;
    }

    private static List<(string Before, string After, int Caret, char Typed)> XamlKeystrokes()
    {
        var text = TypingWorkload.Xaml;
        var typing = string.Concat(Enumerable.Repeat("\r\n        <Border Padding=\"2\"><Label Content=\"a\"/></Border>", 4))[..Keystrokes];
        var keystrokes = new List<(string, string, int, char)>(Keystrokes);
        TypingWorkload.Replay(text, TypingWorkload.MiddleAfter(text, "</Grid>"), typing, (before, after, caret, typed) => keystrokes.Add((before, after, caret, typed)));
        return keystrokes;
    }

    [Fact]
    public void RecentLocationsFindEachChangeWithoutAllocating()
    {
        var keystrokes = CSharpKeystrokes();
        long before = TypingWorkload.Allocated(() =>
        {
            foreach (var k in keystrokes) _ = OriginalTextHelpers.Between(k.Before, k.After);
        });
        long after = TypingWorkload.Allocated(() =>
        {
            foreach (var k in keystrokes) _ = TextChange.Between(k.Before, k.After);
        });
        Row("Recent locations: the change a keystroke made (C#)", before / Keystrokes, after / Keystrokes);
        Assert.Equal(0, after);
        foreach (var k in keystrokes) Assert.Equal(OriginalTextHelpers.Between(k.Before, k.After), TextChange.Between(k.Before, k.After));
    }

    [Fact]
    public void BookmarksFollowTypingWithoutListingEveryLine()
    {
        var keystrokes = CSharpKeystrokes();
        int[] bookmarks = [100, 5_000, 12_000, 15_000, 19_000];
        // What the bookmarks list does after every keystroke in a file with bookmarks: move them, count the lines, read their texts.
        long Follow(Func<string, int, string> lineText) => TypingWorkload.Allocated(() =>
        {
            foreach (var k in keystrokes)
            {
                var moved = LineAnchors.Follow(k.Before, k.After, bookmarks);
                _ = LineTarget.CountLines(k.After);
                foreach (var line in moved) _ = lineText(k.After, line);
            }
        });
        long before = Follow(OriginalTextHelpers.LineText), after = Follow(LineAnchors.LineText);
        Row("Bookmarks following an edit, 5 bookmarks (C#)", before / Keystrokes, after / Keystrokes);
        Assert.True(after / Keystrokes <= 2_048, $"{after / Keystrokes:N0} bytes per keystroke");
    }

    [Fact]
    public void CSharpTypingPlansAllocateLittle()
    {
        var keystrokes = CSharpKeystrokes();
        long before = TypingWorkload.Allocated(() =>
        {
            foreach (var k in keystrokes) _ = OriginalCSharpTyping.GetEdit(k.Before, k.Caret, 0, k.Typed.ToString());
        });
        long after = TypingWorkload.Allocated(() =>
        {
            foreach (var k in keystrokes) _ = CSharpTypingService.GetEdit(k.Before, k.Caret, 0, k.Typed.ToString());
        });
        Row("C# typing plan, 200 characters of code", before / Keystrokes, after / Keystrokes);
        Assert.True(after / Keystrokes <= 256, $"{after / Keystrokes:N0} bytes per keystroke");
        // A bracket, quote or Enter scans the file up to the caret to know whether it is in code, and what is open there.
        var text = TypingWorkload.CSharp;
        int caret = TypingWorkload.MiddleAfter(text, "label += i.ToString() + \";\";");
        foreach (var input in new[] { "(", "\"", "}", "\n" })
        {
            before = TypingWorkload.Allocated(() => OriginalCSharpTyping.GetEdit(text, caret, 0, input));
            after = TypingWorkload.Allocated(() => CSharpTypingService.GetEdit(text, caret, 0, input));
            Row($"C# typing plan for {Name(input)} in the middle of the file", before, after, "B per keystroke");
            Assert.True(after <= 4_096, $"{input}: {after:N0} bytes");
            Assert.Equal(OriginalCSharpTyping.GetEdit(text, caret, 0, input), CSharpTypingService.GetEdit(text, caret, 0, input));
        }
    }

    [Fact]
    public void XamlTypingPlansScanTheFileOnceWithoutCopyingIt()
    {
        var keystrokes = XamlKeystrokes();
        int length = TypingWorkload.Xaml.Length;
        foreach (var typed in new[] { '>', '"', '/', '\n' })
        {
            var hits = keystrokes.Where(k => k.Typed == typed).ToArray();
            Assert.NotEmpty(hits);
            OriginalXamlTyping.ScannedCharacters = 0;
            XamlTypingService.ScannedCharacters = 0;
            long before = TypingWorkload.Allocated(() =>
            {
                foreach (var k in hits) _ = OriginalXamlTyping.GetEdit(k.Before, k.Caret, 0, k.Typed.ToString());
            });
            long after = TypingWorkload.Allocated(() =>
            {
                foreach (var k in hits) _ = XamlTypingService.GetEdit(k.Before, k.Caret, 0, k.Typed.ToString());
            });
            long scannedBefore = OriginalXamlTyping.ScannedCharacters / hits.Length, scannedAfter = XamlTypingService.ScannedCharacters / hits.Length;
            Row($"XAML typing plan for {Name(typed.ToString())} ({hits.Length} of them)", before / hits.Length, after / hits.Length);
            Row($"XAML typing plan for {Name(typed.ToString())}, characters scanned", scannedBefore, scannedAfter, "characters per keystroke");
            Assert.True(after / hits.Length <= 4_096, $"{typed}: {after / hits.Length:N0} bytes per keystroke");
            // One pass at most: the scan to the caret, and for '>' the rest of the file after it.
            Assert.True(scannedAfter <= length + 1, $"{typed}: {scannedAfter:N0} characters per keystroke");
            foreach (var k in hits) Assert.Equal(OriginalXamlTyping.GetEdit(k.Before, k.Caret, 0, k.Typed.ToString()), XamlTypingService.GetEdit(k.Before, k.Caret, 0, k.Typed.ToString()));
        }
        // Other characters return at once.
        long letters = TypingWorkload.Allocated(() =>
        {
            foreach (var k in keystrokes.Where(k => char.IsLetter(k.Typed))) _ = XamlTypingService.GetEdit(k.Before, k.Caret, 0, k.Typed.ToString());
        });
        Assert.True(letters <= 1_024 * 64, $"{letters:N0} bytes for the letters, which only make their one-character strings here");
    }

    [Fact]
    public void FoldingAfterAPauseMakesTitlesOnlyForWhatFolds()
    {
        var text = CSharpKeystrokes()[^1].After;
        long before = TypingWorkload.Allocated(() => OriginalCSharpFolding.Find(text));
        long after = TypingWorkload.Allocated(() => CSharpFolding.Find(text));
        Row("C# folding after a pause (whole file, not per keystroke)", before, after, "B per pause");
        Assert.True(after <= before / 2, $"{after:N0} bytes, {before:N0} before");
        Assert.Equal(OriginalCSharpFolding.Find(text), CSharpFolding.Find(text));
    }

    [Fact]
    public void InlineHintsMoveInPlace()
    {
        var keystrokes = CSharpKeystrokes();
        // About one hint every other line, as parameter names and inferred types give a file of calls.
        var hints = Enumerable.Range(0, TypingWorkload.CSharpLines / 2).Select(index => new InlayHint(index * 80 + 7, index % 2 == 0 ? "count:" : ": int", index % 2 == 0 ? "Parameter" : "Type")).ToArray();
        var original = new OriginalInlayHints();
        original.Set(hints);
        var points = new ShiftingPoints<InlayHint>();
        points.Set(hints.Select(hint => (hint.Position, hint)));
        long before = TypingWorkload.Allocated(() =>
        {
            foreach (var k in keystrokes) original.Shift(k.Caret, 0, 1);
        });
        long after = TypingWorkload.Allocated(() =>
        {
            foreach (var k in keystrokes) points.Shift(k.Caret, 0, 1);
        });
        Row($"Inline hints moved by an edit ({hints.Length:N0} hints)", before / Keystrokes, after / Keystrokes);
        Assert.Equal(0, after);
        Assert.Equal(original.Hints.Select(hint => hint.Position), Enumerable.Range(0, points.Count).Select(index => points[index].Position));
    }

    [Fact]
    public void TheDocumentModelTakesEachKeystrokeInConstantSpace()
    {
        // Unchanged, measured for the record: setting the text, and the dirty flag and title the tab reads.
        var keystrokes = CSharpKeystrokes();
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "Typing.cs"), keystrokes[0].Before, diskHash: "saved");
        long bytes = TypingWorkload.Allocated(() =>
        {
            foreach (var k in keystrokes)
            {
                state.Content = k.After;
                _ = state.IsDirty;
                _ = state.Title;
            }
        });
        Row("Document text, dirty flag and tab title", bytes / Keystrokes, bytes / Keystrokes);
        Assert.True(bytes / Keystrokes <= 512, $"{bytes / Keystrokes:N0} bytes per keystroke");
    }

    private static string Name(string input) => input switch { "\n" => "Enter", "\"" => "a quote", ">" => "'>'", "/" => "'/'", _ => $"'{input}'" };
}
