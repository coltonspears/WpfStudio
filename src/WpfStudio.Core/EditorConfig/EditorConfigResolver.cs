namespace WpfStudio.Core.EditorConfig;

/// <summary>
/// Finds the <c>.editorconfig</c> files that apply to a path, from its folder up to the first one that says
/// <c>root = true</c>, and merges their matching sections. Parsed files are kept until they change on disk, so asking
/// again costs one file-system check per folder. Safe to call from any thread.
/// </summary>
public sealed class EditorConfigResolver(bool? ignoreCase = null)
{
    public const string FileName = ".editorconfig";
    private readonly bool _ignoreCase = ignoreCase ?? OperatingSystem.IsWindows();
    private readonly Dictionary<string, (DateTime Written, long Length, EditorConfigFile File)> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    /// <summary>Raised by <see cref="Invalidate"/>: an <c>.editorconfig</c> was saved or written, so open editors look again.</summary>
    public event EventHandler? Changed;

    public EditorConfigProperties Resolve(string path)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return EditorConfigProperties.Empty;
        }
        var chain = new List<EditorConfigFile>();
        for (var directory = Path.GetDirectoryName(fullPath); !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
        {
            if (Read(Path.Combine(directory, FileName)) is not { } file) continue;
            chain.Add(file);
            if (file.IsRoot) break;
        }
        if (chain.Count == 0) return EditorConfigProperties.Empty;
        var values = new Dictionary<string, EditorConfigValue>(StringComparer.OrdinalIgnoreCase);
        // The file nearest the path is read last, so its sections win.
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var file = chain[i];
            var relative = Path.GetRelativePath(Path.GetDirectoryName(file.Path)!, fullPath).Replace('\\', '/');
            foreach (var section in file.Sections)
            {
                if (!section.Glob.IsMatch(relative)) continue;
                foreach (var (key, value) in section.Properties)
                {
                    if (value.Equals("unset", StringComparison.OrdinalIgnoreCase)) values.Remove(key);
                    else values[key] = new(value, file.Path);
                }
            }
        }
        return new(values);
    }

    /// <summary>Drops every parsed file, so the next request reads them again.</summary>
    public void Invalidate()
    {
        lock (_gate) _files.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private EditorConfigFile? Read(string path)
    {
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists)
            {
                Forget(path);
                return null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
        lock (_gate)
        {
            if (_files.TryGetValue(path, out var cached) && cached.Written == info.LastWriteTimeUtc && cached.Length == info.Length) return cached.File;
        }
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        var file = EditorConfigFile.Parse(path, text, _ignoreCase);
        lock (_gate) _files[path] = (info.LastWriteTimeUtc, info.Length, file);
        return file;
    }

    private void Forget(string path)
    {
        lock (_gate) _files.Remove(path);
    }
}
