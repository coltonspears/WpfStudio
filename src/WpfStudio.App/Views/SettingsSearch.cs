using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.Views;

/// <summary>A setting found by its name or description, and where it is.</summary>
/// <param name="Element">The setting's name on the page; null for something on a page that is not built yet, which is then only opened.</param>
public sealed record SettingsSearchResult(string Name, string Note, string Page, string PageTitle, FrameworkElement? Element);

/// <summary>
/// The search of the settings window. It reads the settings off the pages themselves, so a new setting is found without being listed
/// anywhere: each page says which one it is with <see cref="PageProperty"/>, and a page that is built only when it is shown names what
/// is on it with <see cref="TopicsProperty"/>.
/// </summary>
public sealed partial class SettingsSearch(Func<IReadOnlyList<SettingsSearchResult>> read) : ObservableObject
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.RegisterAttached("Page", typeof(string), typeof(SettingsSearch), new PropertyMetadata(null));
    public static string? GetPage(DependencyObject target) => (string?)target.GetValue(PageProperty);
    public static void SetPage(DependencyObject target, string? value) => target.SetValue(PageProperty, value);

    public static readonly DependencyProperty TopicsProperty = DependencyProperty.RegisterAttached("Topics", typeof(IReadOnlyList<string>), typeof(SettingsSearch), new PropertyMetadata(null));
    public static IReadOnlyList<string>? GetTopics(DependencyObject target) => (IReadOnlyList<string>?)target.GetValue(TopicsProperty);
    public static void SetTopics(DependencyObject target, IReadOnlyList<string>? value) => target.SetValue(TopicsProperty, value);

    private IReadOnlyList<SettingsSearchResult>? _entries;

    /// <summary>A result was chosen: its page should show, with the setting in view.</summary>
    public event Action<SettingsSearchResult>? Chosen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching))]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<SettingsSearchResult> Results { get; set; } = [];

    [ObservableProperty]
    public partial SettingsSearchResult? Selected { get; set; }

    public bool IsSearching => Query.Trim().Length > 0;

    partial void OnQueryChanged(string value)
    {
        Results = IsSearching ? Find(_entries ??= read(), value) : [];
        Selected = Results.FirstOrDefault();
    }

    [RelayCommand]
    private void Next() => Move(1);

    [RelayCommand]
    private void Previous() => Move(-1);

    private void Move(int delta)
    {
        if (Results.Count == 0) return;
        var index = Results.TakeWhile(result => !ReferenceEquals(result, Selected)).Count();
        Selected = Results[Math.Clamp(index + delta, 0, Results.Count - 1)];
    }

    [RelayCommand]
    private void Open(SettingsSearchResult? result)
    {
        if ((result ?? Selected) is { } chosen) Chosen?.Invoke(chosen);
    }

    /// <summary>
    /// The settings that have every word typed somewhere in their name, page or description. A name that has them all comes first, then
    /// one that has some of them, then the ones only described with them.
    /// </summary>
    public static IReadOnlyList<SettingsSearchResult> Find(IReadOnlyList<SettingsSearchResult> entries, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        static bool Has(string text, string word) => text.Contains(word, StringComparison.CurrentCultureIgnoreCase);
        return [.. entries
            .Where(entry => words.All(word => Has(entry.Name, word) || Has(entry.PageTitle, word) || Has(entry.Note, word)))
            .OrderByDescending(entry => words.Count(word => Has(entry.Name, word)))
            .Take(40)];
    }

    /// <summary>
    /// Reads the settings off the pages below <paramref name="root"/>: on every page a setting is a semibold name, usually with what it
    /// does right after it. The labels above the groups are semibold too, and all capitals.
    /// </summary>
    /// <param name="titles">The pages by id, as the page list names them.</param>
    public static IReadOnlyList<SettingsSearchResult> Read(DependencyObject root, IReadOnlyDictionary<string, string> titles)
    {
        var entries = new List<SettingsSearchResult>();
        foreach (var page in Below(root).OfType<FrameworkElement>())
        {
            if (GetPage(page) is not { } id || !titles.TryGetValue(id, out var title)) continue;
            entries.Add(new(title, "", id, title, null));
            foreach (var topic in GetTopics(page) ?? []) entries.Add(new(topic, "", id, title, null));
            foreach (var name in Below(page).OfType<TextBlock>())
            {
                if (name.FontWeight != FontWeights.SemiBold || name.Text.Length < 3 || name.Text == title || !name.Text.Any(char.IsLower)) continue;
                var siblings = name.Parent is Panel panel ? panel.Children.OfType<TextBlock>().SkipWhile(block => block != name).Skip(1) : [];
                entries.Add(new(name.Text, siblings.FirstOrDefault(block => block.FontWeight != FontWeights.SemiBold)?.Text ?? "", id, title, name));
            }
        }
        return [.. entries.DistinctBy(entry => (entry.Name, entry.Page))];
    }

    // The logical tree holds what the markup says, also for the pages that were never shown.
    private static IEnumerable<DependencyObject> Below(DependencyObject element)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }
}
