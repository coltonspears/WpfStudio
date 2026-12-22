using WpfStudio.Core.Keymap;

namespace WpfStudio.App.Features.Keymap;

/// <summary>
/// The shortcuts in use: the defaults the main window declares, the user's changes from keymap.json, and saving those
/// changes. The window applies <see cref="Map"/> whenever <see cref="Changed"/> is raised; Settings › Keyboard shortcuts
/// edits it through <see cref="ChangeAsync"/>. Used on the UI thread; only the file is read and written off it.
/// </summary>
public sealed class KeymapService(KeymapStore store)
{
    private readonly SemaphoreSlim _saving = new(1, 1);
    private IReadOnlyList<KeyValuePair<string, IReadOnlyList<Shortcut>>> _defaults = [];
    private Task? _loading;

    public ShortcutMap Map { get; private set; } = new([]);
    /// <summary>Why keymap.json could not be read whole, if it could not; the page shows it.</summary>
    public string? LoadProblem { get; private set; }
    public bool IsLoaded { get; private set; }
    public string FilePath => store.FilePath;

    /// <summary>The map changed: new defaults, the file was read, or the user changed a shortcut.</summary>
    public event Action? Changed;
    /// <summary>A sentence for the status bar: a damaged keymap.json, a shortcut that cannot run here.</summary>
    public event Action<string>? StatusReported;
    /// <summary>A two-key shortcut was started, finished or abandoned in the window.</summary>
    public event Action<ChordStep>? ChordStepped;

    /// <summary>The window's own shortcuts and the Visual Studio chords it can run. The user's changes stay on top.</summary>
    public void SetDefaults(IEnumerable<KeyValuePair<string, IReadOnlyList<Shortcut>>> defaults)
    {
        _defaults = [.. defaults];
        Map = new(_defaults, Map.Overrides);
        Changed?.Invoke();
    }

    /// <summary>Reads keymap.json once; later calls return the same task.</summary>
    public Task LoadAsync() => _loading ??= LoadCoreAsync();

    private async Task LoadCoreAsync()
    {
        var result = await Task.Run(() => store.LoadAsync());
        Map = new(_defaults, result.Overrides);
        LoadProblem = result.Problem;
        IsLoaded = true;
        Changed?.Invoke();
        if (result.Problem is { } problem) StatusReported?.Invoke(problem);
    }

    /// <summary>Applies a change to the map, tells the window, and saves keymap.json.</summary>
    public async Task ChangeAsync(Action<ShortcutMap> change)
    {
        // A change made before the file was read would be lost when the read result replaces the map.
        await LoadAsync();
        change(Map);
        Changed?.Invoke();
        await SaveAsync();
    }

    private async Task SaveAsync()
    {
        await _saving.WaitAsync();
        try
        {
            // Taken inside the gate, so the last write always holds the latest map.
            var overrides = Map.Overrides;
            await Task.Run(() => store.SaveAsync(overrides));
        }
        finally
        {
            _saving.Release();
        }
    }

    public void Report(string status) => StatusReported?.Invoke(status);
    public void ReportChord(ChordStep step) => ChordStepped?.Invoke(step);
}
