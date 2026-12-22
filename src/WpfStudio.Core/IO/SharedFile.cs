using System.Text;

namespace WpfStudio.Core.IO;

/// <summary>
/// Reads a file without standing in the way of the programs that write it, and without being refused while they do. The
/// methods of <see cref="File"/> with the same names let others only read meanwhile. A read of theirs fails while a save, of
/// <see cref="AtomicFile"/> or of another editor, moves a new file over the old one, and while it lasts it makes a program
/// that writes the file in place fail. A setting then came back as its default, or a source file was left out of a search.
/// What is read while a file is written in place can be incomplete; the write's own change notification brings the next read.
/// </summary>
public static class SharedFile
{
    public static FileStream OpenRead(string path, FileOptions options = FileOptions.None, int bufferSize = 4096) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize, options);

    /// <summary>The file's text, in the encoding its byte order mark names, else UTF-8.</summary>
    public static string ReadAllText(string path)
    {
        using var reader = Reader(OpenRead(path, FileOptions.SequentialScan));
        return reader.ReadToEnd();
    }

    /// <inheritdoc cref="ReadAllText(string)"/>
    public static async Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var reader = Reader(OpenRead(path, FileOptions.Asynchronous | FileOptions.SequentialScan));
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    public static byte[] ReadAllBytes(string path)
    {
        using var stream = OpenRead(path, FileOptions.SequentialScan);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    public static async Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = OpenRead(path, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    private static StreamReader Reader(Stream stream) => new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
}
