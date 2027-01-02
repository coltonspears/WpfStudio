using Microsoft.VisualStudio.Language.Intellisense;

namespace WpfStudio.Extensions.Host.Editing.Languages.Actions;

/// <summary>
/// A kind of correction.
/// </summary>
/// <param name="name">Its name.</param>
/// <param name="bases">The kinds that it belongs to.</param>
internal sealed class ActionCategory(string name, IReadOnlyList<ISuggestedActionCategory> bases) : ISuggestedActionCategory
{
    /// <inheritdoc/>
    public string CategoryName => name;

    /// <inheritdoc/>
    public string DisplayName => name;

    /// <inheritdoc/>
    public IEnumerable<ISuggestedActionCategory> BaseCategories => bases;

    /// <inheritdoc/>
    public bool IsOfCategory(string category) =>
        name.Equals(category, StringComparison.OrdinalIgnoreCase) || bases.Any(@base => @base.IsOfCategory(category));
}
