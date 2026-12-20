using System.Globalization;
using System.Text;
using WpfStudio.Core.Search;

namespace WpfStudio.Core.Text.Compare;

/// <summary>Which line breaks a text uses. <see cref="None"/> is a text of one line, which has nothing to compare.</summary>
public enum CompareLineEndings { None, CrLf, Lf, Cr, Mixed }

/// <summary>
/// One side of a comparison as text, with what a reader needs to know about how it is stored: its encoding (empty when the
/// text never was a file, as with the clipboard) and its line breaks.
/// </summary>
public sealed record CompareContent(string Text, string EncodingLabel, CompareLineEndings LineEndings)
{
    /// <summary>Text that is already in memory: an editor buffer, with the encoding it will be saved in, or the clipboard.</summary>
    public static CompareContent FromText(string text, Encoding? encoding = null) =>
        new(text, encoding is null ? "" : CompareInput.EncodingLabel(encoding), CompareInput.LineEndingsOf(text));
}

/// <summary>Why a file could not be read for a comparison. <see cref="Large"/> can still be compared once the user agrees.</summary>
public enum CompareProblem { None, Missing, Binary, Large, TooLarge, Unreadable }

/// <summary>A file read for a comparison: its content, or the problem and a message that says it in plain words.</summary>
public sealed record CompareFileRead(CompareContent? Content, CompareProblem Problem, string Message, long Length = 0)
{
    public bool IsReadable => Content is not null;
}

/// <summary>
/// Prepares text for the diff view: reads files as the editor decodes them, refuses binary ones, holds back large ones until
/// the user agrees, and describes encodings and line breaks so the labels can show them.
/// </summary>
public static class CompareInput
{
    /// <summary>Above this a comparison asks first. The same size past which the Git pane stops comparing a file.</summary>
    public const long AskAboveBytes = 2 * 1024 * 1024;
    /// <summary>Larger files are not compared at all: the editor does not open them either.</summary>
    public const long MaximumBytes = 16 * 1024 * 1024;

    /// <summary>
    /// Reads <paramref name="path"/> for a comparison. A file over <paramref name="askAbove"/> bytes is reported as
    /// <see cref="CompareProblem.Large"/> unless <paramref name="allowLarge"/> is set; nothing over <see cref="MaximumBytes"/> is read.
    /// </summary>
    public static CompareFileRead ReadFile(string path, bool allowLarge, long askAbove = AskAboveBytes)
    {
        var name = Path.GetFileName(path);
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return new(null, CompareProblem.Missing, $"{name} is not on disk any more, so there is nothing to compare it with. Choose another file.");
            if (file.Length > MaximumBytes)
                return new(null, CompareProblem.TooLarge, $"{name} is {Size(file.Length)}. Files over {Size(MaximumBytes)} are not compared; use a dedicated tool for it.", file.Length);
            if (file.Length > askAbove && !allowLarge)
                return new(null, CompareProblem.Large, $"{name} is {Size(file.Length)}. Comparing a file this large can take a while.", file.Length);
            byte[] bytes;
            // Shared, as other readers here are: an editor or a build may be writing the file at this moment.
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length > MaximumBytes)
                    return new(null, CompareProblem.TooLarge, $"{name} is {Size(stream.Length)}. Files over {Size(MaximumBytes)} are not compared; use a dedicated tool for it.", stream.Length);
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
            }
            return FromBytes(bytes, name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (exception is FileNotFoundException or DirectoryNotFoundException)
                return new(null, CompareProblem.Missing, $"{name} is not on disk any more, so there is nothing to compare it with. Choose another file.");
            return new(null, CompareProblem.Unreadable, $"{name} could not be read: {exception.Message}");
        }
    }

    /// <summary>A file's bytes as the editor would decode them, or <see cref="CompareProblem.Binary"/> when they are not text.</summary>
    public static CompareFileRead FromBytes(byte[] bytes, string name)
    {
        // A UTF-32 big-endian mark begins with two zero bytes, and zero bytes are what the binary test looks for: the
        // editor opens such a file as text, so the mark is recognised first. Every other mark is known to the test.
        if (!bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0xFE, 0xFF]) && TextSearch.IsBinary(bytes))
            return new(null, CompareProblem.Binary, $"{name} is a binary file. Only text files can be compared.", bytes.LongLength);
        var (text, encoding) = TextEncoding.Decode(bytes);
        return new(new(text, EncodingLabel(encoding), LineEndingsOf(text)), CompareProblem.None, "", bytes.LongLength);
    }

    /// <summary>The name the status bar gives an encoding: UTF-8, UTF-8 BOM, or the encoding's web name in capitals.</summary>
    public static string EncodingLabel(Encoding encoding) =>
        encoding.WebName.Equals("utf-8", StringComparison.OrdinalIgnoreCase) ? (encoding.GetPreamble().Length > 0 ? "UTF-8 BOM" : "UTF-8")
        : encoding.WebName.ToUpperInvariant();

    /// <summary>The line breaks a text uses: one kind, several kinds (<see cref="CompareLineEndings.Mixed"/>), or none at all.</summary>
    public static CompareLineEndings LineEndingsOf(string text)
    {
        bool crlf = false, lf = false, cr = false;
        for (var i = text.AsSpan().IndexOfAny('\r', '\n'); i >= 0 && i < text.Length; i++)
        {
            if (text[i] == '\n') lf = true;
            else if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    crlf = true;
                    i++;
                }
                else cr = true;
            }
        }
        int kinds = (crlf ? 1 : 0) + (lf ? 1 : 0) + (cr ? 1 : 0);
        return kinds switch
        {
            0 => CompareLineEndings.None,
            > 1 => CompareLineEndings.Mixed,
            _ => crlf ? CompareLineEndings.CrLf : lf ? CompareLineEndings.Lf : CompareLineEndings.Cr
        };
    }

    public static string LineEndingsLabel(CompareLineEndings endings) => endings switch
    {
        CompareLineEndings.CrLf => "CRLF",
        CompareLineEndings.Lf => "LF",
        CompareLineEndings.Cr => "CR",
        CompareLineEndings.Mixed => "mixed line endings",
        _ => ""
    };

    /// <summary>
    /// The text with each line break drawn at the end of its line (␍␊, ␊ or ␍), for a comparison that does not ignore line
    /// endings: the diff splits lines at any break, so without the marks two files that differ only in them look the same.
    /// </summary>
    public static string ShowLineEndings(string text)
    {
        var shown = new StringBuilder(text.Length + text.Length / 16);
        int start = 0;
        while (start < text.Length)
        {
            int end = text.AsSpan(start).IndexOfAny('\r', '\n');
            if (end < 0)
            {
                shown.Append(text, start, text.Length - start);
                break;
            }
            end += start;
            shown.Append(text, start, end - start);
            if (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n')
            {
                shown.Append("␍␊\n");
                start = end + 2;
            }
            else
            {
                shown.Append(text[end] == '\r' ? "␍\n" : "␊\n");
                start = end + 1;
            }
        }
        return shown.ToString();
    }

    /// <summary>A size as people read it: 512 KB, 2.5 MB. Always with a full stop, whatever the machine's culture.</summary>
    public static string Size(long bytes) => bytes < 1024 * 1024
        ? Math.Max(1, (bytes + 1023) / 1024).ToString(CultureInfo.InvariantCulture) + " KB"
        : (bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
}
