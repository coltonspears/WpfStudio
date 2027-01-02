using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// Keeps the values beside the other settings of extensions.
/// </summary>
/// <param name="settings">The settings of extensions.</param>
/// <param name="troubles">Takes what goes wrong in listeners.</param>
internal sealed class UnifiedStore(SettingsManager settings, ITroubles troubles) : IUnifiedStore
{
    private const string Collection = "UnifiedSettings";

    private readonly Registrations<Listener> _listeners = new();

    /// <inheritdoc/>
    public string? Find(string moniker)
    {
        var store = settings.GetReadOnlySettingsStore(SettingsScope.UserSettings);

        return store.PropertyExists(Collection, moniker) ? store.GetString(Collection, moniker) : null;
    }

    /// <inheritdoc/>
    public void Save(IReadOnlyDictionary<string, string> values, Guid source)
    {
        var store = settings.GetWritableSettingsStore(SettingsScope.UserSettings);
        if (!store.CollectionExists(Collection))
        {
            store.CreateCollection(Collection);
        }

        foreach (var (moniker, value) in values)
        {
            store.SetString(Collection, moniker, value);
        }

        foreach (var listener in _listeners.Items)
        {
            Tell(listener, [.. values.Keys.Where(listener.Hears)], source);
        }
    }

    /// <inheritdoc/>
    public IDisposable Listen(Action<SettingsUpdate> handler, IReadOnlyList<string> patterns)
    {
        _listeners.Add(new Listener(handler, patterns), out var cookie);

        return new OnDispose(() => _listeners.Remove(cookie));
    }

    private void Tell(Listener listener, HashSet<string> changed, Guid source)
    {
        if (changed.Count == 0)
        {
            return;
        }

        try
        {
            listener.Handler(new SettingsUpdate(source, changed));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // The values are saved, and the other listeners must still hear of them.
            troubles.Tell(listener.Handler.Target, error);
        }
    }

    private sealed record Listener(Action<SettingsUpdate> Handler, IReadOnlyList<string> Patterns)
    {
        public bool Hears(string moniker) => Patterns.Any(pattern => pattern.EndsWith('*')
            ? moniker.StartsWith(pattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase)
            : moniker.Equals(pattern, StringComparison.OrdinalIgnoreCase));
    }
}
