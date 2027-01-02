using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Settings;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// Shows the settings that a file describes, without running the extension.
/// </summary>
/// <param name="category">The settings.</param>
/// <param name="store">Their values.</param>
internal sealed class DeclaredPageHandler(DeclaredCategory category, IUnifiedStore store) : IOptionsPageHandler
{
    private DeclaredForm? _form;

    /// <inheritdoc/>
    public Task<object> OpenAsync(CancellationToken cancellationToken = default)
    {
        _form = new DeclaredForm(category, store);

        return Task.FromResult<object>(_form.Make());
    }

    /// <inheritdoc/>
    public Task<bool> ApplyAsync(CancellationToken cancellationToken = default)
    {
        if (_form is { Changes.Count: > 0 } form)
        {
            store.Save(form.Changes, Guid.Empty);
        }

        return Task.FromResult(true);
    }

    /// <inheritdoc/>
    public Task CancelAsync(CancellationToken cancellationToken = default)
    {
        _form = null;

        return Task.CompletedTask;
    }
}
