using System.IO;
using System.Text;
using Microsoft.Extensions.Options;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Remembers on disk which extensions are starting. Each window has a file of its own and keeps it open. Windows closes it when the
/// process ends, which tells a window that is gone from one that is still starting its extensions.
/// </summary>
/// <param name="options">Where the data of extensions is kept.</param>
public sealed class StartRecord(IOptions<ExtensionHostOptions> options) : IStartRecord, IDisposable
{
    private readonly Lock _gate = new();
    private readonly List<string> _starting = [];
    private readonly string _name = $"{Guid.NewGuid():N}.txt";
    private FileStream? _file;

    /// <inheritdoc/>
    public IReadOnlyList<string> Crashed { get; private set; } = [];

    private string Folder => Path.Combine(options.Value.Data, "Starting");

    /// <inheritdoc/>
    public void Open()
    {
        lock (_gate)
        {
            List<string> crashed = [];
            foreach (var file in Directory.Exists(Folder) ? Directory.GetFiles(Folder) : [])
            {
                crashed.AddRange(TakeLeft(file));
            }

            Crashed = [.. crashed.Distinct(StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <inheritdoc/>
    public void Begin(string extension)
    {
        lock (_gate)
        {
            _starting.Add(extension);
            Save();
        }
    }

    /// <inheritdoc/>
    public void End(string extension)
    {
        lock (_gate)
        {
            _starting.Remove(extension);
            Save();
        }
    }

    /// <inheritdoc/>
    public void Close()
    {
        lock (_gate)
        {
            _starting.Clear();
            Save();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Close();

    private static List<string> TakeLeft(string path)
    {
        try
        {
            // It can't be opened this way while its window lives.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, bufferSize: 4096, FileOptions.DeleteOnClose);
            using var reader = new StreamReader(file);

            return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private void Save()
    {
        try
        {
            if (_starting.Count == 0)
            {
                _file?.Dispose();
                _file = null;
                File.Delete(Path.Combine(Folder, _name));

                return;
            }

            Directory.CreateDirectory(Folder);
            _file ??= new FileStream(Path.Combine(Folder, _name), FileMode.Create, FileAccess.Write, FileShare.Read);
            _file.SetLength(0);
            _file.Write(Encoding.UTF8.GetBytes(string.Join('\n', _starting)));
            _file.Flush();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Without the record extensions still run. Only a crash can't be told from a normal end.
        }
    }
}
