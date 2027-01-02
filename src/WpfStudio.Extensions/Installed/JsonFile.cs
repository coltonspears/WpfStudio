using System.Text.Json;

namespace WpfStudio.Extensions.Installed;

/// <summary>
/// Reads and writes the small files that say what is installed.
/// </summary>
internal static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>
    /// Reads a file, or returns nothing when it isn't there or is damaged.
    /// </summary>
    /// <typeparam name="T">What it contains.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    public static async Task<T?> ReadAsync<T>(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var stream = File.OpenRead(path);

            return await JsonSerializer.DeserializeAsync<T>(stream, Options, cancellationToken);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return default;
        }
    }

    /// <summary>
    /// Writes a file. It is written beside the old one and then put in its place, so that a crash never leaves half of it.
    /// </summary>
    /// <typeparam name="T">What it contains.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="value">What to write.</param>
    /// <param name="cancellationToken">Ends the writing.</param>
    public static async Task WriteAsync<T>(string path, T value, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        var temporary = path + ".new";
        await using (var stream = File.Create(temporary))
        {
            await JsonSerializer.SerializeAsync(stream, value, Options, cancellationToken);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
