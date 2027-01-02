using Microsoft.VisualStudio.Language.StandardClassification;
using WpfStudio.Extensions.Host.Editing.Formats;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// The kinds of words that extensions can use without defining them, from the editor and from Roslyn.
/// </summary>
internal static class StandardClassifications
{
    private const string Text = "text";
    private const string Formal = PredefinedClassificationTypeNames.FormalLanguage;
    private const string Identifier = PredefinedClassificationTypeNames.Identifier;

    /// <summary>
    /// The kinds, from the general to the special.
    /// </summary>
    public static IReadOnlyList<StandardClassification> All { get; } =
    [
        new(PredefinedClassificationTypeNames.NaturalLanguage, Text),
        new(Formal, Text),
        new(PredefinedClassificationTypeNames.Comment, Formal, "SyntaxComment"),
        new(Identifier, Formal),
        new(PredefinedClassificationTypeNames.Keyword, Formal, "SyntaxKeyword"),
        new(PredefinedClassificationTypeNames.WhiteSpace, Formal),
        new(PredefinedClassificationTypeNames.Operator, Formal),
        new(PredefinedClassificationTypeNames.Literal, Formal),
        new(PredefinedClassificationTypeNames.String, PredefinedClassificationTypeNames.Literal, "SyntaxString"),
        new(PredefinedClassificationTypeNames.Character, PredefinedClassificationTypeNames.Literal, "SyntaxString"),
        new(PredefinedClassificationTypeNames.Number, PredefinedClassificationTypeNames.Literal, "SyntaxNumber"),
        new(PredefinedClassificationTypeNames.Type, Formal, "SyntaxType"),
        new(PredefinedClassificationTypeNames.Other, Formal),
        new(PredefinedClassificationTypeNames.ExcludedCode, Formal, "Subtle"),
        new(PredefinedClassificationTypeNames.PreprocessorKeyword, Formal, "SyntaxComment"),
        new(PredefinedClassificationTypeNames.SymbolDefinition, Formal),
        new(PredefinedClassificationTypeNames.SymbolReference, Formal),
        new(PredefinedClassificationTypeNames.MarkupNode, Formal, "SyntaxType"),
        new(PredefinedClassificationTypeNames.MarkupAttribute, Formal, "SyntaxAttribute"),
        new(PredefinedClassificationTypeNames.MarkupAttributeValue, Formal, "SyntaxString"),
        new("url", Text, "Accent"),
        new("class name", Identifier, "SyntaxType"),
        new("record class name", Identifier, "SyntaxType"),
        new("struct name", Identifier, "SyntaxType"),
        new("record struct name", Identifier, "SyntaxType"),
        new("delegate name", Identifier, "SyntaxType"),
        new("module name", Identifier, "SyntaxType"),
        new("interface name", Identifier, "SyntaxInterface"),
        new("enum name", Identifier, "SyntaxEnum"),
        new("type parameter name", Identifier, "SyntaxTypeParameter"),
        new("method name", Identifier, "SyntaxMethod"),
        new("extension method name", Identifier, "SyntaxMethod"),
        new("property name", Identifier, "SyntaxMember"),
        new("field name", Identifier, "SyntaxMember"),
        new("event name", Identifier, "SyntaxMember"),
        new("constant name", Identifier, "SyntaxMember"),
        new("enum member name", Identifier, "SyntaxMember"),
        new("parameter name", Identifier, "SyntaxParameter"),
        new("local name", Identifier),
        new("namespace name", Identifier),
        new("label name", Identifier),
        new("static symbol", Identifier),
        new("keyword - control", PredefinedClassificationTypeNames.Keyword, "SyntaxKeyword"),
        new("operator - overloaded", PredefinedClassificationTypeNames.Operator),
        new("punctuation", Formal),
        new("preprocessor text", Formal),
        new("string - verbatim", PredefinedClassificationTypeNames.String, "SyntaxString"),
        new("string - escape character", PredefinedClassificationTypeNames.String, "SyntaxNumber"),
        new("xml doc comment - text", PredefinedClassificationTypeNames.Comment, "SyntaxComment"),
        new("xml doc comment - name", PredefinedClassificationTypeNames.Comment, "SyntaxComment"),
        new("xml doc comment - delimiter", PredefinedClassificationTypeNames.Comment, "SyntaxComment"),
        new("xml doc comment - attribute name", PredefinedClassificationTypeNames.Comment, "SyntaxComment"),
        new("xml doc comment - attribute value", PredefinedClassificationTypeNames.Comment, "SyntaxComment"),
    ];

    /// <summary>
    /// The looks of those that have a colour.
    /// </summary>
    public static IEnumerable<ThemeFormat> Formats => All.Where(kind => kind.Color is not null).Select(kind => new ThemeFormat(kind.Name, kind.Color));
}
