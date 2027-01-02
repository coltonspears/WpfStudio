using System.Collections.Concurrent;
using System.Windows;
using ICSharpCode.AvalonEdit.Highlighting;
using WpfStudio.Extensions.Grammars.Coloring;

namespace WpfStudio.App.Controls.Editor.Grammars;

/// <summary>
/// The theme's colors for the names that grammars use. The names are a habit that TextMate began, not a fixed list.
/// </summary>
internal static class ScopeColors
{
    private static readonly HighlightingColor s_comment = Create("SyntaxComment");
    private static readonly HighlightingColor s_string = Create("SyntaxString");
    private static readonly HighlightingColor s_number = Create("SyntaxNumber");
    private static readonly HighlightingColor s_keyword = Create("SyntaxKeyword");
    private static readonly HighlightingColor s_type = Create("SyntaxType");
    private static readonly HighlightingColor s_method = Create("SyntaxMethod");
    private static readonly HighlightingColor s_member = Create("SyntaxMember");
    private static readonly HighlightingColor s_attribute = Create("SyntaxAttribute");

    // The longest first, so that "keyword.operator" comes before "keyword".
    private static readonly IReadOnlyList<ScopeColor> s_colors = new ScopeColor[]
    {
        new("comment", s_comment),
        new("string", s_string),
        new("constant", s_number),
        new("constant.language", s_keyword),
        new("constant.character", s_string),
        new("keyword", s_keyword),
        new("keyword.operator", null),
        new("keyword.operator.new", s_keyword),
        new("keyword.operator.expression", s_keyword),
        new("keyword.operator.logical.python", s_keyword),
        new("keyword.operator.word", s_keyword),
        new("keyword.operator.wordlike", s_keyword),
        new("storage", s_keyword),
        new("entity.name.function", s_method),
        new("entity.name.type", s_type),
        new("entity.name.class", s_type),
        new("entity.name.struct", s_type),
        new("entity.name.enum", s_type),
        new("entity.name.type.namespace", null),
        new("entity.name.tag", s_type),
        new("entity.name.section", s_keyword),
        new("entity.name.variable", s_member),
        new("entity.other.attribute-name", s_attribute),
        new("entity.other.inherited-class", s_type),
        new("support.function", s_method),
        new("support.class", s_type),
        new("support.type", s_type),
        new("support.type.property-name", s_attribute),
        new("support.constant", s_member),
        new("support.variable", s_member),
        new("variable", null),
        new("variable.language", s_keyword),
        new("variable.parameter", Create("SyntaxParameter")),
        new("variable.other.property", s_member),
        new("variable.other.member", s_member),
        new("heading", s_keyword),
        new("markup.heading", s_keyword),
        new("markup.bold", CreateBold()),
        new("markup.italic", CreateItalic()),
        new("markup.inline.raw", s_string),
        new("markup.raw", s_string),
        new("markup.quote", s_comment),
        new("markup.underline.link", s_attribute),
        new("markup.inserted", Create("SuccessBrush")),
        new("markup.deleted", Create("DangerBrush")),
        new("markup.changed", Create("WarningBrush")),
        new("invalid", Create("DangerBrush")),

        // Code within a text, such as "${name}", isn't a part of the text.
        new("meta.embedded", null),
        new("meta.template.expression", null),
        new("meta.interpolation", null),
        new("punctuation.section.embedded", null),
        new("source", null)
    }.OrderByDescending(color => color.Scope.Length).ToArray();

    private static readonly ConcurrentDictionary<string, ScopeColor?> s_known = new();

    /// <summary>
    /// Finds the color of some text.
    /// </summary>
    /// <param name="names">Its names, of which the closest that has a color counts.</param>
    /// <returns>Null for that of plain text.</returns>
    public static HighlightingColor? Find(ScopePath? names)
    {
        for (var name = names; name is not null; name = name.Outer)
        {
            if (s_known.GetOrAdd(name.Name, FindName) is { } found)
            {
                return found.Color;
            }
        }

        return null;
    }

    private static ScopeColor? FindName(string name) => s_colors.FirstOrDefault(color => color.Fits(name));

    // Extensions are told what kind of word a part of the text is by the name of its color.
    private static HighlightingColor Create(string brush) => new() { Name = brush, Foreground = new ResourceHighlightingBrush(brush) };

    private static HighlightingColor CreateBold() => new() { FontWeight = FontWeights.SemiBold };

    private static HighlightingColor CreateItalic() => new() { FontStyle = FontStyles.Italic };
}
