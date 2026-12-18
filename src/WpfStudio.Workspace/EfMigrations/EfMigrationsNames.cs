using System.Globalization;

namespace WpfStudio.Workspace.EfMigrations;

/// <summary>
/// The name box of Add migration: a migration's name becomes a C# class name, so it must be an identifier that is not a keyword,
/// and the tool refuses a name an existing migration has (in any letter case) and the name of their base class.
/// Checked here, without Roslyn, so the window does not load the compiler for it.
/// </summary>
public static class EfMigrationsNames
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default",
        "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out",
        "override", "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
        "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using",
        "virtual", "void", "volatile", "while",
    };

    /// <summary>Why <paramref name="name"/> cannot be used, in one sentence; empty when it can.</summary>
    public static string Check(string? name, IEnumerable<string> existingNames)
    {
        var text = name?.Trim() ?? "";
        if (text.Length == 0) return "Type a name for the migration, such as AddCustomerEmail.";
        if (char.IsAsciiDigit(text[0])) return "A migration name cannot start with a digit: it becomes a C# class name.";
        if (!IsIdentifier(text)) return "Use only letters, digits and underscores: the name becomes a C# class name.";
        if (Keywords.Contains(text)) return $"\"{text}\" is a C# keyword: choose another name.";
        if (string.Equals(text, "Migration", StringComparison.OrdinalIgnoreCase)) return "\"Migration\" is the class every migration derives from: choose another name.";
        if (existingNames.Any(existing => string.Equals(existing, text, StringComparison.OrdinalIgnoreCase))) return $"A migration named {text} exists already: choose another name.";
        return "";
    }

    /// <summary>A C# identifier as the language defines one: a letter or underscore, then letters, digits, connectors, combining and formatting characters.</summary>
    public static bool IsIdentifier(string text)
    {
        if (text.Length == 0 || !(text[0] == '_' || IsLetter(CharUnicodeInfo.GetUnicodeCategory(text, 0)))) return false;
        for (var index = 1; index < text.Length; index++)
        {
            if (char.IsLowSurrogate(text[index])) continue;
            var category = CharUnicodeInfo.GetUnicodeCategory(text, index);
            if (!IsLetter(category) && category is not (UnicodeCategory.DecimalDigitNumber or UnicodeCategory.ConnectorPunctuation
                or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format)) return false;
        }
        return true;
    }

    private static bool IsLetter(UnicodeCategory category) => category is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
        or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber;
}
