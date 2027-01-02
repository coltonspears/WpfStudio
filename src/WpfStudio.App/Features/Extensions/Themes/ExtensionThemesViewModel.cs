using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;

namespace WpfStudio.App.Features.Extensions.Themes;

/// <summary>
/// The color themes of extensions in the settings, and which kind of theme the window has.
/// </summary>
public sealed partial class ExtensionThemesViewModel : ObservableRecipient, IRecipient<ThemeChangedMessage>, IRecipient<ThemesOfferedMessage>
{
    private readonly IThemeService _themes;

    /// <summary>
    /// Creates the list.
    /// </summary>
    /// <param name="themes">The window's themes.</param>
    /// <param name="messenger">Tells of new themes and of the one that is chosen.</param>
    public ExtensionThemesViewModel(IThemeService themes, IMessenger messenger)
        : base(messenger)
    {
        _themes = themes;
        Fill();
        IsActive = true;
    }

    /// <summary>
    /// The themes.
    /// </summary>
    public ObservableCollection<ExtensionThemeViewModel> Items { get; } = [];

    /// <summary>
    /// Whether there are any.
    /// </summary>
    [ObservableProperty]
    public partial bool HasItems { get; private set; }

    /// <summary>
    /// Whether the window is light now, with a theme of its own or one of an extension.
    /// </summary>
    [ObservableProperty]
    public partial bool IsLight { get; private set; }

    /// <inheritdoc/>
    public void Receive(ThemeChangedMessage message) => Mark();

    /// <inheritdoc/>
    public void Receive(ThemesOfferedMessage message) => Fill();

    private void Fill()
    {
        Items.Clear();
        foreach (var palette in _themes.Offered)
        {
            Items.Add(new ExtensionThemeViewModel(palette));
        }

        HasItems = Items.Count > 0;
        Mark();
    }

    private void Mark()
    {
        IsLight = _themes.Palette.IsLight;
        foreach (var item in Items)
        {
            item.IsSelected = item.Name == _themes.Palette.Name;
        }
    }
}
