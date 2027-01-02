namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// Sorts the gallery's extensions and finds what they are about.
/// </summary>
public static class GalleryRowsEx
{
    private const int MaxTopics = 9;
    private const int FewestPerTopic = 3;

    /// <summary>
    /// The extensions in an order that the user chose.
    /// </summary>
    public static IEnumerable<GalleryRow> InOrder(this IEnumerable<GalleryRow> rows, GalleryOrder order) => order switch
    {
        GalleryOrder.Name      => rows.OrderBy(row => row.Extension.Name, StringComparer.CurrentCultureIgnoreCase),
        GalleryOrder.Publisher => rows
            .OrderBy(row => row.Extension.Author, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(row => row.Extension.Name, StringComparer.CurrentCultureIgnoreCase),
        _                      => rows.OrderByDescending(row => row.Extension.Published)
    };

    /// <summary>
    /// The tags that several extensions have, the commonest first.
    /// </summary>
    public static IReadOnlyList<string> Topics(this IEnumerable<GalleryRow> rows) =>
    [
        .. rows
            .SelectMany(row => row.Extension.Tags.Select(tag => tag.ToLowerInvariant()).Distinct())
            .GroupBy(tag => tag)
            .Where(tag => tag.Count() >= FewestPerTopic)
            .OrderByDescending(tag => tag.Count())
            .ThenBy(tag => tag.Key, StringComparer.Ordinal)
            .Take(MaxTopics)
            .Select(tag => tag.Key)
    ];
}
