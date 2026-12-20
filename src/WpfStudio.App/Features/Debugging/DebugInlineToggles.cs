using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts;
using WpfStudio.Core.Debugging.DebugInline;
using WpfStudio.Core.Threading;

namespace WpfStudio.App.Features.Debugging;

/// <summary>
/// Whether the editor shows variables' values at the end of lines while debugging, as the View menu and the command palette
/// change it. It is saved to its own file as soon as it changes; the file is read once, in the background, when first asked for.
/// </summary>
public sealed partial class DebugInlineToggles(string path, CancellationToken lifetime) : ObservableObject
{
    private readonly SerialDebouncedWork _save = new(lifetime);
    private bool _loading;
    // A toggle changed before the file was read wins over the file.
    private bool _changed;

    /// <summary>Each variable's value after the lines of the stopped member that use it. On unless turned off.</summary>
    [ObservableProperty]
    public partial bool ShowValues { get; set; } = true;

    partial void OnShowValuesChanged(bool value) => Save();

    /// <summary>Completes when the saved toggle has been read (or found missing).</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    public Task LoadAsync()
    {
        return Loaded = LoadCoreAsync();
        async Task LoadCoreAsync()
        {
            var saved = await DebugInlineSettings.LoadAsync(path, lifetime);
            if (_changed) return;
            _loading = true;
            try
            {
                ShowValues = saved.ShowValues;
            }
            finally
            {
                _loading = false;
            }
        }
    }

    private void Save()
    {
        if (_loading) return;
        _changed = true;
        var settings = new DebugInlineSettings { ShowValues = ShowValues };
        _save.ScheduleBackgroundAsync(TimeSpan.Zero, token => settings.SaveAsync(path, token)).Forget();
    }
}
