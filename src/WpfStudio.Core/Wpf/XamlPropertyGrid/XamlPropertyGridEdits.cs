using System.Xml;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using SourceElement = WpfStudio.Core.Wpf.XamlPropertySourceDocument.Element;

namespace WpfStudio.Core.Wpf.XamlPropertyGrid;

/// <summary>
/// The one text edit that sets, replaces or removes an attribute, and the element as it reads after it. With <see cref="Error"/> nothing is
/// written; when the element changed underneath, <see cref="Element"/> is the element read again (null when it is gone) and <see cref="IsStale"/> is set.
/// </summary>
public sealed record XamlPropertyGridEditPlan(TextEdit? Edit, XamlPropertyGridElement? Element, string? Error = null, bool IsStale = false);

/// <summary>Plans attribute edits for the property editor. Every plan checks the element is still what was read and that the result is well formed.</summary>
public static class XamlPropertyGridEdits
{
    public const string StaleMessage = "The element changed since its properties were read. They have been read again; make the change again.";
    public const string GoneMessage = "The element is no longer where it was. Put the caret in it and open Element properties again.";

    /// <summary>
    /// Sets <paramref name="property"/> to <paramref name="value"/> (decoded text, escaped here), or removes the attribute when <paramref name="value"/> is null.
    /// A new attribute goes after the last one, on the same line when the attributes share a line, else on a new line indented like the last one.
    /// </summary>
    public static XamlPropertyGridEditPlan Plan(string text, XamlPropertyGridElement expected, string property, string? value)
    {
        if (!XamlPropertyGridReader.TryParse(text, out var document, out var parseError)) return new(null, null, parseError, IsStale: true);
        var source = document!.Elements.FirstOrDefault(element => element.Start == expected.Start && !element.Xml.Name.LocalName.Contains('.'));
        if (source is null || source.StartTagEnd > text.Length || text[source.Start..source.StartTagEnd] != expected.StartTag)
        {
            var again = XamlPropertyGridReader.Relocate(text, expected);
            return new(null, again, again is null ? GoneMessage : StaleMessage, IsStale: true);
        }
        if (expected.PropertyElements.FirstOrDefault(element => element.Member == property) is not null)
            return new(null, expected, $"{property} is set in an element. Change it there, or delete that element first.");
        if (value is not null)
        {
            try
            {
                XmlConvert.VerifyXmlChars(value);
            }
            catch (XmlException)
            {
                return new(null, expected, "The value has a character XAML cannot hold.");
            }
        }

        var attribute = source.Attributes.FirstOrDefault(candidate => !candidate.Xml.IsNamespaceDeclaration && candidate.Name == property);
        TextEdit edit;
        if (value is null)
        {
            if (attribute is null) return new(null, expected);
            edit = new(attribute.LeadingStart, attribute.End - attribute.LeadingStart, "");
        }
        else if (attribute is not null)
        {
            var escaped = XamlPropertyGridValues.Escape(value, attribute.Quote);
            if (text[attribute.ValueStart..attribute.ValueEnd] == escaped) return new(null, expected);
            edit = new(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart, escaped);
        }
        else
        {
            try
            {
                XmlConvert.VerifyName(property);
            }
            catch (XmlException)
            {
                return new(null, expected, $"'{property}' cannot be written as an attribute name.");
            }
            var quote = PreferredQuote(source);
            var (start, separator) = Insertion(source, text);
            edit = new(start, 0, separator + property + "=" + quote + XamlPropertyGridValues.Escape(value, quote) + quote);
        }

        var after = WorkspaceEditTransaction.ApplyTextEdits(text, [edit]);
        var read = XamlPropertyGridReader.ReadElement(after, expected.Start);
        if (read.Element is null) return new(null, expected, "The change would leave the XAML not well formed, so it was not made.");
        return new(edit, read.Element);
    }

    private static char PreferredQuote(SourceElement element)
    {
        for (var current = element; current is not null; current = current.Parent)
            if (current.Attributes.LastOrDefault() is { } attribute) return attribute.Quote;
        return '"';
    }

    /// <summary>Where a new attribute goes and what comes before it: a space, or the line break and indentation of the last attribute that starts a line.</summary>
    private static (int Start, string Separator) Insertion(SourceElement element, string text)
    {
        var start = element.Attributes.LastOrDefault()?.End ?? element.NameEnd;
        var multiline = element.Attributes.LastOrDefault(attribute => text.AsSpan(attribute.LeadingStart, attribute.Start - attribute.LeadingStart).ContainsAny('\r', '\n'));
        if (multiline is null) return (start, " ");
        var trivia = text[multiline.LeadingStart..multiline.Start];
        var lastNewline = trivia.LastIndexOfAny(['\r', '\n']);
        var newlineStart = lastNewline > 0 && trivia[lastNewline] == '\n' && trivia[lastNewline - 1] == '\r' ? lastNewline - 1 : lastNewline;
        return (start, trivia[newlineStart..]);
    }
}
