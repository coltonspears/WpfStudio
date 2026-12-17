using System.Text;

namespace WpfStudio.Core.Text;

/// <summary>An encoding the status bar offers, with the name it shows.</summary>
public sealed record TextEncodingChoice(string Label, Encoding Encoding);

/// <summary>A file's bytes read in a chosen encoding.</summary>
/// <param name="Encoding">What saving writes: the chosen encoding, with its byte order mark when the file had one.</param>
/// <param name="RoundTrips">False when some bytes are not valid in that encoding: they read as replacement characters, and saving writes those.</param>
public sealed record ReopenedText(string Text, Encoding Encoding, bool RoundTrips);

/// <summary>
/// The encodings the status bar lets a file be reopened or saved in, their names, and reading bytes in one of them.
/// <see cref="TextEncoding"/> decides an encoding by itself; this is for when the user decides.
/// </summary>
public static class TextEncodings
{
    public static Encoding Utf8 { get; } = new UTF8Encoding(false);
    public static Encoding Utf8WithBom { get; } = new UTF8Encoding(true);
    public static Encoding Utf16LittleEndian { get; } = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
    public static Encoding Utf16BigEndian { get; } = new UnicodeEncoding(bigEndian: true, byteOrderMark: true);
    /// <summary>Western European Windows text; Latin-1 where the code page is not available.</summary>
    public static Encoding Windows1252 { get; } = CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;

    /// <summary>The fixed list, in the order the menus show it.</summary>
    public static IReadOnlyList<TextEncodingChoice> Common { get; } =
        [.. new[] { Utf8, Utf8WithBom, Utf16LittleEndian, Utf16BigEndian, Windows1252 }.Select(encoding => new TextEncodingChoice(Label(encoding), encoding))];

    /// <summary>The fixed list, then <paramref name="current"/> when it is none of them, such as a file read in another code page.</summary>
    public static IReadOnlyList<TextEncodingChoice> ChoicesFor(Encoding current) =>
        Common.Any(choice => Same(choice.Encoding, current)) ? Common : [.. Common, new(Label(current), current)];

    /// <summary>True when both write the same bytes: the same code page and the same byte order mark.</summary>
    public static bool Same(Encoding first, Encoding second) =>
        first.CodePage == second.CodePage && first.GetPreamble().AsSpan().SequenceEqual(second.GetPreamble());

    /// <summary>The name the status bar shows, such as "UTF-8 with BOM", "UTF-16 LE" or "Windows-1251".</summary>
    public static string Label(Encoding encoding) => encoding.CodePage switch
    {
        65001 => encoding.GetPreamble().Length > 0 ? "UTF-8 with BOM" : "UTF-8",
        1200 => "UTF-16 LE",
        1201 => "UTF-16 BE",
        12000 => "UTF-32 LE",
        12001 => "UTF-32 BE",
        28591 => "Latin-1",
        20127 => "ASCII",
        _ when encoding.WebName.StartsWith("windows-", StringComparison.OrdinalIgnoreCase) => "Windows-" + encoding.WebName["windows-".Length..],
        _ => encoding.WebName.ToUpperInvariant(),
    };

    /// <summary>
    /// The byte order mark <paramref name="bytes"/> start with, as the encoding it marks; null without one. UTF-32 LE is
    /// checked before UTF-16 LE, whose mark is its start.
    /// </summary>
    public static Encoding? MarkedEncoding(ReadOnlySpan<byte> bytes) => bytes switch
    {
        [0xEF, 0xBB, 0xBF, ..] => Utf8WithBom,
        [0xFF, 0xFE, 0x00, 0x00, ..] => new UTF32Encoding(bigEndian: false, byteOrderMark: true),
        [0x00, 0x00, 0xFE, 0xFF, ..] => new UTF32Encoding(bigEndian: true, byteOrderMark: true),
        [0xFF, 0xFE, ..] => Utf16LittleEndian,
        [0xFE, 0xFF, ..] => Utf16BigEndian,
        _ => null,
    };

    /// <summary>
    /// Reads <paramref name="bytes"/> as <paramref name="encoding"/>, whatever they look like. A byte order mark of that same
    /// encoding is not part of the text, and is kept for saving: reopening only changes how the bytes are read, never them.
    /// A different mark is read as characters, as the user asked.
    /// </summary>
    public static ReopenedText Read(byte[] bytes, Encoding encoding)
    {
        var mark = MarkedEncoding(bytes);
        var hasOwnMark = mark is not null && mark.CodePage == encoding.CodePage;
        var keep = encoding.CodePage switch
        {
            65001 => hasOwnMark ? Utf8WithBom : Utf8,
            1200 => Utf16LittleEndian,
            1201 => Utf16BigEndian,
            _ => encoding,
        };
        var skip = hasOwnMark ? mark!.GetPreamble().Length : 0;
        var text = encoding.GetString(bytes, skip, bytes.Length - skip);
        var again = encoding.GetBytes(text);
        var roundTrips = again.AsSpan().SequenceEqual(bytes.AsSpan(skip));
        // UTF-16 always writes its mark, so a UTF-16 file without one gains it on save; that is still the same text.
        return new(text, keep, roundTrips);
    }
}
