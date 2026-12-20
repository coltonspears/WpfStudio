using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts;
using WpfStudio.Core.Git;
using WpfStudio.Core.Threading;

namespace WpfStudio.App.Features.Git;

/// <summary>
/// The editor's two blame toggles, as the View menu and the command palette change them. They are saved to their own file
/// as soon as they change; the file is read once, in the background, when the toggles are first asked for.
/// </summary>
public sealed partial class GitBlameLineToggles(string path, CancellationToken lifetime) : ObservableObject
{
    private readonly SerialDebouncedWork _save = new(lifetime);
    private bool _loading;
    // A toggle changed before the file was read wins over the file.
    private bool _changed;

    /// <summary>The author, age and subject of the caret line's last commit, after the line's end.</summary>
    [ObservableProperty]
    public partial bool ShowCurrentLine { get; set; } = true;

    /// <summary>The blame margin left of the line numbers.</summary>
    [ObservableProperty]
    public partial bool ShowEveryLine { get; set; }

    partial void OnShowCurrentLineChanged(bool value) => Save();
    partial void OnShowEveryLineChanged(bool value) => Save();

    /// <summary>Completes when the saved toggles have been read (or found missing).</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    public Task LoadAsync()
    {
        return Loaded = LoadCoreAsync();
        async Task LoadCoreAsync()
        {
            var saved = await GitBlameLineSettings.LoadAsync(path, lifetime);
            if (_changed) return;
            _loading = true;
            try
            {
                ShowCurrentLine = saved.ShowCurrentLine;
                ShowEveryLine = saved.ShowEveryLine;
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
        var settings = new GitBlameLineSettings { ShowCurrentLine = ShowCurrentLine, ShowEveryLine = ShowEveryLine };
        _save.ScheduleBackgroundAsync(TimeSpan.Zero, token => settings.SaveAsync(path, token)).Forget();
    }
}
