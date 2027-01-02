using System.Diagnostics;

namespace WpfStudio.Extensions.Installed;

/// <summary>
/// Keeps two windows of WpfStudio from changing what is installed at the same time.
/// </summary>
internal static class StoreLock
{
    private const string FileName = ".lock";

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Waits until no other window changes anything in the folder. Whoever gets the result must dispose it after the change.
    /// </summary>
    /// <param name="folder">The folder of the installed extensions.</param>
    /// <param name="patience">How long to wait for the others.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <exception cref="IOException">Another window was busy all the time.</exception>
    public static async Task<IDisposable> TakeAsync(string folder, TimeSpan patience, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, FileName);
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                // Windows closes it when the process ends, however it ends. So nobody waits for a window that is gone.
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (waited.Elapsed < patience)
            {
                await Task.Delay(Pause, cancellationToken);
            }
        }
    }
}
