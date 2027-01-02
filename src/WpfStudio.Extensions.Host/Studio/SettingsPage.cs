using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Host.Packages;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// The page for settings that WpfStudio draws itself.
/// </summary>
/// <typeparam name="T">The settings.</typeparam>
/// <param name="settings">The settings.</param>
/// <param name="messenger">Tells the extension that they have changed.</param>
internal sealed class SettingsPage<T>(StudioSettings<T> settings, IMessenger messenger) : IOptionsPageHandler
    where T : class, new()
{
    private T? _draft;

    /// <inheritdoc/>
    public Task<object> OpenAsync(CancellationToken cancellationToken = default)
    {
        _draft = settings.Copy();

        return Task.FromResult<object>(PropertyForm.Of(_draft)
            ?? throw new NotSupportedException($"{typeof(T).Name} has a property that can't be typed. Such settings need a page of their own, added with {nameof(IStudioBuilder.AddOptionsPage)}."));
    }

    /// <inheritdoc/>
    public Task<bool> ApplyAsync(CancellationToken cancellationToken = default)
    {
        if (_draft is not null)
        {
            settings.Save(_draft);
            messenger.Send(new SettingsSavedMessage<T>(settings.Value));
        }

        return Task.FromResult(true);
    }

    /// <inheritdoc/>
    public Task CancelAsync(CancellationToken cancellationToken = default)
    {
        _draft = null;

        return Task.CompletedTask;
    }
}
