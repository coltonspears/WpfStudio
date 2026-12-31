using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.Features.EditorFonts;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.ChoiceInputs;

namespace WpfStudio.App.Services;

/// <summary>
/// Installed font families, fixed-width ones first since code is aligned in columns. Measuring every installed font
/// takes a moment, so the list fills in from a background thread the first time it is shown.
/// </summary>
public sealed class FontCatalog : ObservableObject
{
    private bool _listingFamilies;
    private FontListing _listing = FontListing.Empty;

    /// <summary>
    /// The names of <see cref="Choices"/>, for a list that needs no more than those.
    /// </summary>
    public IReadOnlyList<string> Families
    {
        get
        {
            StartListing();

            return field ?? [];
        }
        private set;
    }

    /// <summary>
    /// The installed fonts with what a list says about each. It fills in as <see cref="Families"/> does, and with it.
    /// </summary>
    public IReadOnlyList<FontChoice> Choices
    {
        get
        {
            StartListing();

            return _listing.Choices;
        }
    }

    /// <summary>
    /// Every name an installed family goes by, its own and the localized one the list shows, to tell whether a family a setting
    /// or a XAML file names is installed. Empty until <see cref="Families"/> has filled in.
    /// </summary>
    public IReadOnlyCollection<string> Names { get; private set; } = [];

    /// <summary>
    /// The installed font that <paramref name="value"/>, a name or a list of names, is drawn with; null when none of them is installed
    /// or the fonts have not been read yet.
    /// </summary>
    public FontChoice? Find(string? value) =>
        ChoiceInputFonts
            .Families(value)
            .Select(name => _listing.ByName.GetValueOrDefault(name))
            .FirstOrDefault(choice => choice is not null);

    private void StartListing()
    {
        if (_listingFamilies)
        {
            return;
        }

        _listingFamilies = true;
        LoadFamiliesAsync().Forget();
    }

    private async Task LoadFamiliesAsync()
    {
        IReadOnlyList<string> families;

        try
        {
            _listing = await Task.Run(InstalledFonts.Read).ConfigureAwait(false);
            families = [.. _listing.Choices.Select(choice => choice.Name)];
        }
        catch (Exception)
        {
            // The settings page only needs something to offer.
            families = [EditorSettings.DefaultFontFamily];
        }

        Names = [.. _listing.ByName.Keys];
        Families = families;
        // Not through the first reader's dispatcher: that reader may be on a thread that never runs one.
        if (Application.Current?.Dispatcher is { } ui)
        {
            _ = ui.BeginInvoke(() => OnPropertyChanged(nameof(Families)));
        }
        else
        {
            OnPropertyChanged(nameof(Families));
        }
    }
}
