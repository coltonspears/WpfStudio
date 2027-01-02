using System.Collections.Concurrent;
using Microsoft.VisualStudio.Language.StandardClassification;

namespace WpfStudio.Extensions.Host.Editing.Words;

/// <summary>
/// The kinds of words behind the names of the editor's colors. Each language names its colors in its own way, but most of them alike.
/// </summary>
internal static class WordKinds
{
    /// <summary>
    /// The kind of signs that only hold the code together.
    /// </summary>
    public const string Punctuation = "punctuation";

    // The first that fits counts, so the special ones come before the general ones.
    private static readonly WordKind[] s_kinds =
    [
        new("interpolation", null),
        new("comment", PredefinedClassificationTypeNames.Comment),
        new("doctag", PredefinedClassificationTypeNames.Comment),
        new("xmlstring", PredefinedClassificationTypeNames.Comment),
        new("xmlpunctuation", PredefinedClassificationTypeNames.Comment),
        new("preprocessor", PredefinedClassificationTypeNames.PreprocessorKeyword),
        new("keyword", PredefinedClassificationTypeNames.Keyword),
        new("modifier", PredefinedClassificationTypeNames.Keyword),
        new("statement", PredefinedClassificationTypeNames.Keyword),
        new("visibility", PredefinedClassificationTypeNames.Keyword),
        new("getsetaddremove", PredefinedClassificationTypeNames.Keyword),
        new("truefalse", PredefinedClassificationTypeNames.Keyword),
        new("this", PredefinedClassificationTypeNames.Keyword),
        new("namespace", PredefinedClassificationTypeNames.Keyword),
        new("bool", PredefinedClassificationTypeNames.Keyword),
        new("null", PredefinedClassificationTypeNames.Keyword),
        new("literals", PredefinedClassificationTypeNames.Keyword),
        new("punctuation", Punctuation),
        new("curlybraces", Punctuation),
        new("colon", Punctuation),
        new("slash", Punctuation),
        new("assignment", Punctuation),
        new("operator", PredefinedClassificationTypeNames.Operator),
        new("attributevalue", PredefinedClassificationTypeNames.MarkupAttributeValue),
        new("attribute", PredefinedClassificationTypeNames.MarkupAttribute),
        new("method", "method name"),
        new("functioncall", "method name"),
        new("string", PredefinedClassificationTypeNames.String),
        new("char", PredefinedClassificationTypeNames.Character),
        new("number", PredefinedClassificationTypeNames.Number),
        new("digit", PredefinedClassificationTypeNames.Number),
        new("member", "property name"),
        new("fieldname", "property name"),
        new("parameter", "parameter name"),
        new("type", PredefinedClassificationTypeNames.Type),
        new("tag", PredefinedClassificationTypeNames.MarkupNode)
    ];

    private static readonly ConcurrentDictionary<string, string?> s_known = new();

    /// <summary>
    /// Finds the kind of word that a color stands for.
    /// </summary>
    /// <param name="color">The color's name.</param>
    /// <returns>The name of the kind, or null when the color doesn't tell.</returns>
    public static string? Of(string? color) => s_known.GetOrAdd(color ?? "", Find);

    private static string? Find(string color) => s_kinds.FirstOrDefault(kind => color.Contains(kind.Part, StringComparison.OrdinalIgnoreCase))?.Kind;
}
