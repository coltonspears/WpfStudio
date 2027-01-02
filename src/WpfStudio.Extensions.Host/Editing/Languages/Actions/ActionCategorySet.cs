using System.Collections;
using Microsoft.VisualStudio.Language.Intellisense;

namespace WpfStudio.Extensions.Host.Editing.Languages.Actions;

/// <summary>
/// Several kinds of corrections.
/// </summary>
/// <param name="names">Their names.</param>
/// <param name="find">Finds a kind by its name.</param>
internal sealed class ActionCategorySet(IReadOnlyList<string> names, Func<string, ISuggestedActionCategory?> find) : ISuggestedActionCategorySet
{
    /// <inheritdoc/>
    public bool Contains(string categoryName) => find(categoryName) is { } category
        ? names.Any(category.IsOfCategory)
        : names.Contains(categoryName, StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator() => names.GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
