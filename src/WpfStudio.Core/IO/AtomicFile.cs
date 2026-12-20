namespace WpfStudio.Core.IO;

/// <summary>Replaces a file in one step, so a crash or a cancelled write leaves the old content or the new content, never part of either.</summary>
public static class AtomicFile
{
    /// <param name="writeThrough">Also push the new content to the disk before it replaces the old, for data whose purpose is surviving a crash.</param>
    public static async Task WriteAsync(string path, byte[] bytes, CancellationToken cancellationToken = default, bool writeThrough = false)
    {
        path = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        // Unique per write: overlapping writers to one path must not share a temporary file. Hidden, since a script can be saved into the user's own folders.
        var temporary = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var options = writeThrough ? FileOptions.Asynchronous | FileOptions.WriteThrough : FileOptions.Asynchronous;
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, options))
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await ReplaceAsync(temporary, path, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // A leftover temporary file must not replace the result of the write.
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    // About three quarters of a second in all: longer than a scanner or a reader keeps a small file, short enough that a file
    // which really cannot be replaced is still reported while the person is looking.
    private static readonly int[] ReplaceRetryDelays = [10, 25, 50, 100, 200, 400];

    private static async Task ReplaceAsync(string temporary, string path, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // There is no asynchronous move, and the file may live on a slow or network drive.
                await Task.Run(() => File.Move(temporary, path, true), CancellationToken.None).ConfigureAwait(false);
                return;
            }
            // Windows refuses to replace a file that another program has open without sharing its deletion: a virus scanner
            // or an indexer reading what was written a moment ago, a tool reading the saved text. They let go within
            // milliseconds, so a save straight after another one waits for that instead of failing.
            catch (Exception exception) when (attempt < ReplaceRetryDelays.Length && IsHeldByAnotherProgram(exception))
            {
                // A cancelled wait leaves the old content in place, as a write cancelled before the move does.
                await Task.Delay(ReplaceRetryDelays[attempt], cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Whether a failed replacement can succeed a moment later: the destination is open elsewhere, which Windows reports as a sharing violation, a lock violation or a denied access.</summary>
    public static bool IsHeldByAnotherProgram(Exception exception) => exception switch
    {
        UnauthorizedAccessException => true,
        FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException or PathTooLongException => false,
        IOException io => (io.HResult & 0xFFFF) is 32 or 33, // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
        _ => false,
    };
}
