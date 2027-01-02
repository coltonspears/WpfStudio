using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.StandardClassification;
using Microsoft.VisualStudio.Text.Classification;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// Gives extensions the kinds of words that every language has.
/// </summary>
/// <param name="kinds">All kinds of words.</param>
[Export(typeof(IStandardClassificationService))]
[method: ImportingConstructor]
internal sealed class StandardWords(IClassificationTypeRegistryService kinds) : IStandardClassificationService
{
    /// <inheritdoc/>
    public IClassificationType NaturalLanguage => Find(PredefinedClassificationTypeNames.NaturalLanguage);

    /// <inheritdoc/>
    public IClassificationType FormalLanguage => Find(PredefinedClassificationTypeNames.FormalLanguage);

    /// <inheritdoc/>
    public IClassificationType Comment => Find(PredefinedClassificationTypeNames.Comment);

    /// <inheritdoc/>
    public IClassificationType Identifier => Find(PredefinedClassificationTypeNames.Identifier);

    /// <inheritdoc/>
    public IClassificationType Keyword => Find(PredefinedClassificationTypeNames.Keyword);

    /// <inheritdoc/>
    public IClassificationType WhiteSpace => Find(PredefinedClassificationTypeNames.WhiteSpace);

    /// <inheritdoc/>
    public IClassificationType Operator => Find(PredefinedClassificationTypeNames.Operator);

    /// <inheritdoc/>
    public IClassificationType Literal => Find(PredefinedClassificationTypeNames.Literal);

    /// <inheritdoc/>
    public IClassificationType NumberLiteral => Find(PredefinedClassificationTypeNames.Number);

    /// <inheritdoc/>
    public IClassificationType StringLiteral => Find(PredefinedClassificationTypeNames.String);

    /// <inheritdoc/>
    public IClassificationType CharacterLiteral => Find(PredefinedClassificationTypeNames.Character);

    /// <inheritdoc/>
    public IClassificationType Other => Find(PredefinedClassificationTypeNames.Other);

    /// <inheritdoc/>
    public IClassificationType ExcludedCode => Find(PredefinedClassificationTypeNames.ExcludedCode);

    /// <inheritdoc/>
    public IClassificationType PreprocessorKeyword => Find(PredefinedClassificationTypeNames.PreprocessorKeyword);

    /// <inheritdoc/>
    public IClassificationType SymbolDefinition => Find(PredefinedClassificationTypeNames.SymbolDefinition);

    /// <inheritdoc/>
    public IClassificationType SymbolReference => Find(PredefinedClassificationTypeNames.SymbolReference);

    private IClassificationType Find(string name) =>
        kinds.GetClassificationType(name) ?? throw new InvalidOperationException($"WpfStudio doesn't define the kind of word \"{name}\".");
}
