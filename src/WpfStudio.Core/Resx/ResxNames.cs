using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Resx;

/// <summary>Checks and suggestions for resource names, which become C# property names when a strongly typed class is generated.</summary>
public static class ResxNames
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default",
        "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out",
        "override", "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
        "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
        "using", "virtual", "void", "volatile", "while"
    };

    /// <summary>Names the generated class uses for itself, which no resource property can take.</summary>
    private static readonly string[] Reserved = ["ResourceManager", "Culture"];

    /// <summary>
    /// Why <paramref name="name"/> cannot be a new resource name, or null when it can. <paramref name="existing"/> are the
    /// names already in the family; <paramref name="current"/> is the entry being renamed, which may keep its own name.
    /// </summary>
    public static string? Validate(string name, IEnumerable<string> existing, bool stronglyTyped, string? current = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Enter a name.";
        if (name != name.Trim()) return "The name cannot start or end with a space.";
        if (existing.FirstOrDefault(other => other.Equals(name, StringComparison.OrdinalIgnoreCase) && other != current) is { } taken)
            return taken == name ? $"{name} is already a resource." : $"{taken} is already a resource; names differing only in case clash in generated code and in case-insensitive lookups.";
        if (stronglyTyped)
        {
            if (!IsIdentifier(name)) return "The strongly typed class needs a C# identifier: letters, digits and underscores, not starting with a digit.";
            if (Keywords.Contains(name)) return $"{name} is a C# keyword.";
            if (Reserved.Contains(name, StringComparer.Ordinal)) return $"{name} is a member of the generated class.";
        }
        return null;
    }

    /// <summary>True when <paramref name="name"/> is a C# identifier without the @ prefix (keywords included; check them apart).</summary>
    public static bool IsIdentifier(string name)
    {
        if (name.Length == 0) return false;
        if (!IsIdentifierStart(name[0])) return false;
        for (int i = 1; i < name.Length; i++) if (!IsIdentifierPart(name[i])) return false;
        return true;
    }

    public static bool IsKeyword(string name) => Keywords.Contains(name);

    private static bool IsIdentifierStart(char c) => c == '_' || char.GetUnicodeCategory(c) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
        or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber;

    private static bool IsIdentifierPart(char c) => IsIdentifierStart(c) || char.GetUnicodeCategory(c) is UnicodeCategory.DecimalDigitNumber
        or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format;

    /// <summary>
    /// A name for a resource holding <paramref name="text"/>: its first words in Pascal case ("Save changes?" becomes
    /// <c>SaveChanges</c>), made unique against <paramref name="existing"/> with a number.
    /// </summary>
    public static string Suggest(string text, IEnumerable<string> existing)
    {
        var builder = new StringBuilder();
        int words = 0;
        bool startWord = true;
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (startWord)
                {
                    if (++words > 5) break;
                    builder.Append(char.ToUpperInvariant(c));
                    startWord = false;
                }
                else builder.Append(c);
            }
            else startWord = true;
            if (builder.Length >= 40) break;
        }
        var name = builder.ToString();
        if (name.Length == 0) name = "Text";
        if (char.IsDigit(name[0])) name = "_" + name;
        if (Keywords.Contains(name) || Reserved.Contains(name)) name += "Text";
        var taken = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (int n = 2; ; n++) if (!taken.Contains(name + n)) return name + n;
    }

    /// <summary>A free name for a copy: <c>Name_Copy</c>, then <c>Name_Copy2</c> and so on.</summary>
    public static string CopyName(string name, IEnumerable<string> existing)
    {
        var taken = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var copy = name + "_Copy";
        if (!taken.Contains(copy)) return copy;
        for (int n = 2; ; n++) if (!taken.Contains(copy + n)) return copy + n;
    }
}
