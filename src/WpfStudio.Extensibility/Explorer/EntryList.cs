using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfStudio.Extensibility.Explorer;

/// <summary>
/// Entries that an extension keeps itself. Set <see cref="Entries"/> again to change what is shown.
/// </summary>
/// <param name="place">Where the entries stand.</param>
public sealed partial class EntryList(EntryPlace place = EntryPlace.Last) : ObservableObject, IEntryList
{
    /// <inheritdoc/>
    public EntryPlace Place => place;

    /// <inheritdoc/>
    public bool HasEntries => Entries.Count > 0;

    /// <inheritdoc/>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEntries))]
    public partial IReadOnlyList<ExplorerEntry> Entries { get; set; } = [];
}
