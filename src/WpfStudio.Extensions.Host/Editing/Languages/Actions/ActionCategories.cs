using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using WpfStudio.Extensions.Host.Editing.Parts;
using Names = Microsoft.VisualStudio.Language.Intellisense.PredefinedSuggestedActionCategoryNames;

namespace WpfStudio.Extensions.Host.Editing.Languages.Actions;

/// <summary>
/// The kinds of corrections, those of extensions included.
/// </summary>
[Export(typeof(ISuggestedActionCategoryRegistryService))]
[Export(typeof(ISuggestedActionCategoryRegistryService2))]
internal sealed class ActionCategories : ISuggestedActionCategoryRegistryService2
{
    private readonly Dictionary<string, ISuggestedActionCategory> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Takes the kinds that there always are, and those of extensions.
    /// </summary>
    /// <param name="definitions">The kinds of extensions.</param>
    [ImportingConstructor]
    public ActionCategories([ImportMany] IEnumerable<Lazy<SuggestedActionCategoryDefinition, PartInfo>> definitions)
    {
        Add(Names.Any);
        Add(Names.CodeFix, Names.Any);
        Add(Names.ErrorFix, Names.CodeFix);
        Add(Names.StyleFix, Names.CodeFix);
        Add(Names.Refactoring, Names.Any);
        var waiting = definitions
            .Select(definition => definition.Metadata)
            .Where(definition => !_known.ContainsKey(definition.Name))
            .ToList();
        while (waiting.FirstOrDefault(definition => definition.Bases.All(_known.ContainsKey)) is { } next)
        {
            Add(next.Name, [.. next.Bases]);
            waiting.Remove(next);
        }

        Any = CreateSuggestedActionCategorySet(Names.Any);
        AllCodeFixes = CreateSuggestedActionCategorySet(Names.CodeFix);
        AllRefactorings = CreateSuggestedActionCategorySet(Names.Refactoring);
        AllCodeFixesAndRefactorings = CreateSuggestedActionCategorySet(Names.CodeFix, Names.Refactoring);
    }

    /// <inheritdoc/>
    public IEnumerable<ISuggestedActionCategory> Categories => _known.Values;

    /// <inheritdoc/>
    public ISuggestedActionCategorySet Any { get; }

    /// <inheritdoc/>
    public ISuggestedActionCategorySet AllCodeFixes { get; }

    /// <inheritdoc/>
    public ISuggestedActionCategorySet AllRefactorings { get; }

    /// <inheritdoc/>
    public ISuggestedActionCategorySet AllCodeFixesAndRefactorings { get; }

    /// <inheritdoc/>
    public ISuggestedActionCategory? GetCategory(string categoryName) => _known.GetValueOrDefault(categoryName);

    /// <inheritdoc/>
    public ISuggestedActionCategorySet CreateSuggestedActionCategorySet(IEnumerable<string> categories) => new ActionCategorySet([.. categories], GetCategory);

    /// <inheritdoc/>
    public ISuggestedActionCategorySet CreateSuggestedActionCategorySet(params string[] categories) => new ActionCategorySet(categories, GetCategory);

    /// <inheritdoc/>
    public IEnumerable<ISuggestedActionCategory> OrderCategoriesByPrecedence(ISuggestedActionCategorySet categorySet) => _known.Values
        .Where(category => categorySet.Contains(category.CategoryName))
        .OrderByDescending(category => IsFix(category.CategoryName));

    /// <summary>
    /// Whether a kind corrects something, rather than only changes its form.
    /// </summary>
    /// <param name="name">The name of the kind.</param>
    public bool IsFix(string name) => GetCategory(name)?.IsOfCategory(Names.Refactoring) != true;

    private void Add(string name, params string[] bases) => _known[name] = new ActionCategory(name, [.. bases.Select(@base => _known[@base])]);
}
