using System.Security.Cryptography;
using System.Text;
using WpfStudio.Core.IO;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Projects.UserSecrets;

/// <summary>
/// What secrets.json held when it was read: its keys (or why they cannot be read), and what a write must keep, which is its
/// encoding and line breaks, and the fingerprint that tells whether the file changed on disk since.
/// </summary>
public sealed record UserSecretsSnapshot(string Path, bool Exists, string? Fingerprint, Encoding Encoding, string NewLine, bool FinalNewLine, UserSecretsParse Content)
{
    public bool IsMalformed => Content.Problem is not null;
}

/// <summary>secrets.json changed on disk after it was read: the caller offers to reload it or to overwrite it.</summary>
public sealed class UserSecretsChangedOnDiskException(string message) : InvalidOperationException(message);

/// <summary>
/// Reads and writes a project's secrets.json under a root (<see cref="UserSecretsLocation"/>). A write replaces the file in one
/// step, in its own encoding and line breaks, only over the content it was prepared from, and never over a file that is not
/// valid JSON; it then reads the file back and puts the previous bytes back when it does not hold exactly the intended keys.
/// No message of this class holds a value.
/// </summary>
public class UserSecretsStore(UserSecretsLocation location)
{
    public UserSecretsLocation Location { get; } = location;

    public async Task<UserSecretsSnapshot> ReadAsync(string id, CancellationToken cancellationToken)
    {
        var path = Location.PathFor(id);
        var bytes = await ReadBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return Snapshot(path, bytes);
    }

    private static UserSecretsSnapshot Snapshot(string path, byte[]? bytes)
    {
        if (bytes is null) return new(path, false, null, new UTF8Encoding(false), Environment.NewLine, true, new([], null, false));
        var (text, encoding) = TextEncoding.Decode(bytes);
        var newLine = UserSecretsJson.NewLineOf(text, Environment.NewLine);
        return new(path, true, Fingerprint(bytes), encoding, newLine, text.Length == 0 || text.EndsWith('\n'), UserSecretsJson.Parse(text, UserSecretsLocation.FileName));
    }

    private static async Task<byte[]?> ReadBytesAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static string Fingerprint(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>True when the file on disk is no longer what <paramref name="basis"/> read.</summary>
    public static async Task<bool> ChangedSinceAsync(UserSecretsSnapshot basis, CancellationToken cancellationToken)
    {
        var bytes = await ReadBytesAsync(basis.Path, cancellationToken).ConfigureAwait(false);
        return (bytes is null ? null : Fingerprint(bytes)) != basis.Fingerprint;
    }

    /// <summary>
    /// Writes <paramref name="pairs"/> as the whole content of the file <paramref name="basis"/> was read from, and returns what
    /// is on disk afterwards. Throws <see cref="UserSecretsChangedOnDiskException"/> when the file changed since, unless
    /// <paramref name="overwrite"/>; a file that is not valid JSON now is never replaced.
    /// </summary>
    /// <remarks>Virtual so a test can hold a write while it checks what the overlay allows meanwhile.</remarks>
    public virtual async Task<UserSecretsSnapshot> WriteAsync(UserSecretsSnapshot basis, IReadOnlyList<UserSecretsPair> pairs, bool overwrite, CancellationToken cancellationToken)
    {
        var path = basis.Path;
        var previous = await ReadBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var current = Snapshot(path, previous);
        if (current.Fingerprint != basis.Fingerprint && !overwrite)
            throw new UserSecretsChangedOnDiskException("secrets.json changed on disk after it was read. Reload it to see the change, or overwrite it with what is shown here.");
        if (current.IsMalformed)
            throw new InvalidOperationException($"{current.Content.Problem} It was not changed: open the file and correct it, then reload.");
        var keys = pairs.Select(pair => pair.Key).ToList();
        if (keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Count) throw new InvalidOperationException("Two secrets have the same key; nothing was written.");

        // The file keeps the encoding and line breaks it has now (the overwritten one's, when overwriting).
        var shape = previous is null ? basis : current;
        var text = UserSecretsJson.Write(pairs, shape.NewLine, shape.FinalNewLine);
        var (bytes, _) = TextEncoding.Encode(text, shape.Encoding);
        await AtomicFile.WriteAsync(path, bytes, cancellationToken).ConfigureAwait(false);
        RestrictToOwner(path);

        string? problem;
        UserSecretsSnapshot written;
        try
        {
            written = Snapshot(path, await File.ReadAllBytesAsync(path, CancellationToken.None).ConfigureAwait(false));
            problem = written.IsMalformed || !written.Content.Pairs.SequenceEqual(pairs) ? "it does not read back as written" : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = exception.Message;
            written = basis;
        }
        if (problem is null) return written;
        if (previous is not null) await AtomicFile.WriteAsync(path, previous, CancellationToken.None).ConfigureAwait(false);
        else File.Delete(path);
        throw new InvalidOperationException($"secrets.json was put back as it was because the change could not be verified: {problem}.");
    }

    /// <summary>Creates an empty secrets.json (<c>{}</c>) when there is none, so it can be opened; an existing file is left alone.</summary>
    public async Task<string> EnsureFileAsync(string id, CancellationToken cancellationToken)
    {
        var path = Location.PathFor(id);
        if (File.Exists(path)) return path;
        await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes("{}" + Environment.NewLine), cancellationToken).ConfigureAwait(false);
        RestrictToOwner(path);
        return path;
    }

    /// <summary>
    /// Outside Windows the folder and the file are made readable by their owner only, as dotnet user-secrets does. On Windows
    /// the profile folder they are in is already private to the user.
    /// </summary>
    private static void RestrictToOwner(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.SetUnixFileMode(Path.GetDirectoryName(path)!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
