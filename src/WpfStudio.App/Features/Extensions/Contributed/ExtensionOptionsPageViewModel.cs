using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Extensibility.Contributions;

namespace WpfStudio.App.Features.Extensions.Contributed;

/// <summary>
/// One page of an extension's settings.
/// </summary>
public sealed partial class ExtensionOptionsPageViewModel : ObservableObject
{
    private readonly ContributedOptionsPage _page;

    /// <summary>
    /// Creates the page. Its content is made when it is opened.
    /// </summary>
    public ExtensionOptionsPageViewModel(ContributedOptionsPage page)
    {
        _page = page;
    }

    /// <summary>
    /// What identifies it.
    /// </summary>
    public string Id => _page.Id;

    /// <summary>
    /// The heading it stands below.
    /// </summary>
    public string Category => _page.Category;

    /// <summary>
    /// Its name.
    /// </summary>
    public string Title => _page.Title;

    /// <summary>
    /// The name of the extension it belongs to.
    /// </summary>
    public string Owner => _page.Owner;

    /// <summary>
    /// What the extension shows on the page, or null before it was opened.
    /// </summary>
    [ObservableProperty]
    public partial object? Content { get; private set; }

    /// <summary>
    /// Loads the settings. Does nothing when the page is open already.
    /// </summary>
    public async Task OpenAsync(CancellationToken cancellationToken = default) =>
        Content ??= await _page.Handler.OpenAsync(cancellationToken);

    /// <summary>
    /// Saves the page. False when it refuses.
    /// </summary>
    public Task<bool> SaveAsync(CancellationToken cancellationToken = default) => _page.Handler.ApplyAsync(cancellationToken);

    /// <summary>
    /// Goes back to what was saved last.
    /// </summary>
    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        await _page.Handler.CancelAsync(cancellationToken);
        Content = await _page.Handler.OpenAsync(cancellationToken);
    }
}
