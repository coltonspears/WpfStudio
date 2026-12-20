using System.Text;
using WpfStudio.Core.IO;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Projects;

/// <summary>
/// Writes a reviewed change to a project file or launchSettings.json the safe way: only over the text the change was
/// computed from, in the file's own encoding and byte order mark, in one atomic step, and then read back and checked. A
/// file that does not read back as intended gets its previous bytes back, and the caller is told why.
/// </summary>
public static class VerifiedFileWriter
{
    /// <summary>The file's text and encoding; an empty text and UTF-8 for a file that does not exist.</summary>
    public static async Task<(string Text, Encoding Encoding, bool Exists)> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return ("", new UTF8Encoding(false), false);
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var (text, encoding) = TextEncoding.Decode(bytes);
        return (text, encoding, true);
    }

    /// <param name="before">The text the change was computed from: the write is refused when the file holds anything else now.</param>
    /// <param name="verify">Checks the text read back after the write; null when it is right, otherwise what is wrong.</param>
    public static async Task WriteAsync(string path, string before, string after, Func<string, string?> verify, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(path);
        var exists = File.Exists(path);
        byte[]? previous = exists ? await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false) : null;
        var (current, encoding) = previous != null ? TextEncoding.Decode(previous) : ("", new UTF8Encoding(false));
        if (current != before) throw new InvalidOperationException($"{name} changed on disk after the change was prepared. Reopen project properties and make the change again.");
        var (bytes, _) = TextEncoding.Encode(after, encoding);
        await AtomicFile.WriteAsync(path, bytes, cancellationToken).ConfigureAwait(false);
        string? problem;
        try
        {
            var (readBack, _) = TextEncoding.Decode(await File.ReadAllBytesAsync(path, CancellationToken.None).ConfigureAwait(false));
            problem = readBack != after ? "it does not read back as written" : verify(readBack);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = exception.Message;
        }
        if (problem == null) return;
        // Put the previous content back; a file that did not exist before is removed again.
        if (previous != null) await AtomicFile.WriteAsync(path, previous, CancellationToken.None).ConfigureAwait(false);
        else File.Delete(path);
        throw new InvalidOperationException($"{name} was restored to its previous content because the change could not be verified: {problem}");
    }
}
