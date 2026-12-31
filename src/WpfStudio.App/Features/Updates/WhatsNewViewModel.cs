using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Features.Updates;

/// <summary>Help > What's new: the release notes, newest first, and the words they are filtered by.</summary>
public sealed partial class WhatsNewViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Notes))]
    [NotifyPropertyChangedFor(nameof(HasNotes))]
    public partial string Filter { get; set; } = "";

    public IReadOnlyList<ReleaseNote> Notes => Find(ReleaseNoteCatalog.All, Filter);

    public bool HasNotes => Notes.Count > 0;

    /// <summary>The notes that have every word typed somewhere in their title or text.</summary>
    public static IReadOnlyList<ReleaseNote> Find(IReadOnlyList<ReleaseNote> notes, string filter)
    {
        var words = filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return notes;
        return [.. notes.Where(note => words.All(word => Has(note.Title, word) || note.Highlights.Any(highlight => Has(highlight, word))))];
    }

    private static bool Has(string text, string word) => text.Contains(word, StringComparison.CurrentCultureIgnoreCase);
}
