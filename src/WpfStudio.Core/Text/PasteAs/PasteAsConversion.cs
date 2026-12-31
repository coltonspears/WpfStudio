namespace WpfStudio.Core.Text.PasteAs;

/// <summary>What Edit › Paste as turns the clipboard's text into.</summary>
public enum PasteAsKind
{
    /// <summary>A regular C# string literal with escapes: <c>"a\tb"</c>.</summary>
    CSharpString,
    /// <summary>A C# verbatim string: <c>@"C:\a"</c>.</summary>
    VerbatimString,
    /// <summary>A C# raw string literal with as many quotes as it needs.</summary>
    RawString,
    /// <summary>Text with XML's special characters escaped, for XAML attribute values or element content.</summary>
    XmlEscaped,
    /// <summary>The text as comments in the file's language.</summary>
    Comment,
    /// <summary>A file path of the solution as a relative C# string, or a pack URI in XAML.</summary>
    Path,
    /// <summary>C# classes for a JSON sample.</summary>
    JsonClasses,
    /// <summary>C# classes for an XML sample.</summary>
    XmlClasses,
}

/// <summary>The kinds of file Paste as tells apart.</summary>
public enum PasteAsLanguage { Other, CSharp, Xaml, Xml }

/// <summary>Which conversion goes with which file, what each is called, and the conversions of text to text.</summary>
public static class PasteAsConversion
{
    public static PasteAsLanguage LanguageOf(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => PasteAsLanguage.CSharp,
        ".xaml" => PasteAsLanguage.Xaml,
        ".xml" or ".csproj" or ".vbproj" or ".fsproj" or ".props" or ".targets" or ".resx" or ".config" or ".manifest" or ".nuspec" or ".xsd" or ".xslt" or ".ruleset" or ".runsettings" => PasteAsLanguage.Xml,
        _ => PasteAsLanguage.Other,
    };

    /// <summary>What the menu and the palette call the conversion.</summary>
    public static string Label(PasteAsKind kind) => kind switch
    {
        PasteAsKind.CSharpString => "C# string literal",
        PasteAsKind.VerbatimString => "C# verbatim string",
        PasteAsKind.RawString => "C# raw string",
        PasteAsKind.XmlEscaped => "XML-escaped text",
        PasteAsKind.Comment => "Comment",
        PasteAsKind.Path => "Path as a C# string or a pack URI",
        PasteAsKind.JsonClasses => "JSON as C# classes",
        PasteAsKind.XmlClasses => "XML as C# classes",
        _ => kind.ToString(),
    };

    /// <summary>Whether the conversion makes sense in a file of this language.</summary>
    public static bool IsOffered(PasteAsKind kind, PasteAsLanguage language) => kind switch
    {
        PasteAsKind.CSharpString or PasteAsKind.VerbatimString or PasteAsKind.RawString or PasteAsKind.JsonClasses or PasteAsKind.XmlClasses => language == PasteAsLanguage.CSharp,
        PasteAsKind.XmlEscaped => language is PasteAsLanguage.Xaml or PasteAsLanguage.Xml,
        PasteAsKind.Comment => language is PasteAsLanguage.CSharp or PasteAsLanguage.Xaml or PasteAsLanguage.Xml,
        PasteAsKind.Path => language is PasteAsLanguage.CSharp or PasteAsLanguage.Xaml,
        _ => false,
    };

    /// <summary>Why the conversion is not offered in this file, said so the user knows where it works.</summary>
    public static string NotOfferedMessage(PasteAsKind kind) => kind switch
    {
        PasteAsKind.XmlEscaped => "Paste as XML-escaped text works in XAML and XML files.",
        PasteAsKind.Comment => "Paste as comment works in C#, XAML and XML files.",
        PasteAsKind.Path => "Paste as path works in C# and XAML files.",
        _ => $"Paste as {Label(kind)} works in C# files.",
    };

    /// <summary>
    /// The text that goes in at the caret for the conversions that need nothing but the text: the three C# strings, XML
    /// escaping and comments. <paramref name="indentation"/> is the caret line's indentation, which the second and later
    /// lines get; <paramref name="newline"/> is the document's line ending.
    /// </summary>
    public static string Convert(PasteAsKind kind, string text, PasteAsLanguage language, string indentation, string newline) => kind switch
    {
        PasteAsKind.CSharpString => PasteAsCSharpString.Regular(text),
        PasteAsKind.VerbatimString => PasteAsCSharpString.Verbatim(PasteAsInsertion.NormalizeNewLines(text, newline)),
        PasteAsKind.RawString => PasteAsCSharpString.Raw(text, indentation, newline),
        PasteAsKind.XmlEscaped => PasteAsMarkup.Escape(PasteAsInsertion.NormalizeNewLines(text, newline)),
        PasteAsKind.Comment => language == PasteAsLanguage.CSharp ? PasteAsMarkup.CSharpComment(text, indentation, newline) : PasteAsMarkup.XmlComment(text, indentation, newline),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This conversion needs more than the text."),
    };
}
