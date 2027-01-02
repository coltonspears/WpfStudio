namespace WpfStudio.Extensions.Host.Generators;

/// <summary>
/// Runs custom tools.
/// </summary>
internal interface ICustomTools
{
    /// <summary>
    /// Runs the custom tool of a file.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="cancellationToken">Ends the wait before the tool has begun.</param>
    /// <returns>Whether the file has a tool and it made something.</returns>
    Task<bool> RunAsync(string file, CancellationToken cancellationToken = default);
}
