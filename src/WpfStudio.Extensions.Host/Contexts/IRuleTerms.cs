namespace WpfStudio.Extensions.Host.Contexts;

/// <summary>
/// Says whether the terms hold that rules of UI contexts are made of.
/// </summary>
internal interface IRuleTerms
{
    /// <summary>
    /// Whether a term holds now.
    /// </summary>
    /// <param name="term">The term, such as <c>HierSingleSelectionName:.cs$</c>.</param>
    bool Holds(string term);
}
