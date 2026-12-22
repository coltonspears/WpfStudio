using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Text.StickyScopes;

namespace WpfStudio.App.Services;

/// <summary>
/// Sticky scroll as every editor follows it live: whether the headers of the scopes in view are pinned above the text, and at most
/// how many lines. One instance per set of <see cref="EditorPreferences"/>, which every editor and the shell already share, so an
/// editor finds it through its view model's preferences; the shell gives it its file in the data folder when it first asks for it.
/// </summary>
public sealed partial class StickyScrollPreferences : ObservableObject
{
    private static readonly ConditionalWeakTable<EditorPreferences, StickyScrollPreferences> Instances = new();
    private StickyScrollSettingsStore? _store;
    private IUiDispatcher? _dispatcher;
    private bool _loading, _changed;
    private Task _saved = Task.CompletedTask;

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;

    [ObservableProperty]
    public partial int MaximumLines { get; set; } = StickyScopeList.DefaultRows;

    /// <summary>The choices of the settings page's list.</summary>
    public static IReadOnlyList<int> LineChoices { get; } = [.. Enumerable.Range(1, StickyScopeList.MaximumRows)];

    /// <summary>Reports a failed save; the shell sets it to its output.</summary>
    public Action<Exception>? Fault { get; set; }

    /// <summary>The instance of these editor preferences, with defaults until the shell has opened it.</summary>
    public static StickyScrollPreferences For(EditorPreferences preferences) => Instances.GetValue(preferences, _ => new());

    /// <summary>The instance of these editor preferences, reading and saving sticky-scroll.json in <paramref name="directory"/>.</summary>
    public static StickyScrollPreferences Open(EditorPreferences preferences, string directory, IUiDispatcher dispatcher)
    {
        var instance = For(preferences);
        if (instance._store is null)
        {
            instance._store = new StickyScrollSettingsStore(directory);
            instance._dispatcher = dispatcher;
            instance.LoadAsync().Forget(exception => instance.Fault?.Invoke(exception));
        }
        return instance;
    }

    partial void OnMaximumLinesChanged(int value)
    {
        if (value is < 1 or > StickyScopeList.MaximumRows)
        {
            MaximumLines = Math.Clamp(value, 1, StickyScopeList.MaximumRows);
            return;
        }
        Save();
    }

    partial void OnIsEnabledChanged(bool value) => Save();

    [RelayCommand]
    private void Toggle() => IsEnabled = !IsEnabled;

    private async Task LoadAsync()
    {
        if (_store is not { } store || _dispatcher is not { } dispatcher) return;
        // Read on the thread pool: the shell asks for this while the window is being built.
        var settings = await Task.Run(() => store.LoadAsync()).ConfigureAwait(false);
        await dispatcher.InvokeAsync(() =>
        {
            if (_changed) return; // Changed before the file was read: the change wins, and is saved.
            _loading = true;
            try
            {
                (IsEnabled, MaximumLines) = (settings.Enabled, settings.MaximumLines);
            }
            finally
            {
                _loading = false;
            }
        });
    }

    private void Save()
    {
        if (_loading) return;
        _changed = true;
        if (_store is not { } store) return;
        var settings = new StickyScrollSettings { Enabled = IsEnabled, MaximumLines = MaximumLines };
        // One write after another, so a quick second change is not overtaken by the first.
        var previous = _saved;
        _saved = SaveAfterAsync(previous, store, settings);
        _saved.Forget(exception => Fault?.Invoke(exception));
    }

    private static async Task SaveAfterAsync(Task previous, StickyScrollSettingsStore store, StickyScrollSettings settings)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception) { } // The earlier write reported its own failure.
        await store.SaveAsync(settings).ConfigureAwait(false);
    }
}
