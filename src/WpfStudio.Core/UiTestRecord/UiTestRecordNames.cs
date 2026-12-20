using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.UiTestRecord;

/// <summary>
/// The names a recorded test needs: C# identifiers for its class and method, an AutomationId to propose for an element found only by
/// its text or position, and the environment variable a password step reads.
/// </summary>
public static class UiTestRecordNames
{
    public const int MaximumIdentifier = 128;

    // C#'s reserved keywords: none of them names a class or a method without an @.
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default",
        "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out",
        "override", "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
        "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using",
        "virtual", "void", "volatile", "while",
        // Contextual keywords that cannot name a type.
        "var", "dynamic", "record", "file", "scoped", "required", "field",
    };

    /// <summary>
    /// The members the generated class declares besides the test: neither the class nor the test method may take one of these names (a
    /// member cannot share its class's name, and two members cannot share one).
    /// </summary>
    public static IReadOnlyCollection<string> GeneratedMembers { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "AppPath", "Timeout", "PollInterval", "_automation", "_app", "WaitForAsync", "TopLevel", "Describe", "WindowAsync", "GoneAsync", "Find",
        "FindAsync", "FindPath", "FindPathAsync", "FocusElement", "ClickElement", "SetText", "Secret", "SelectItemAsync", "SetToggle", "Press",
        "TextOf", "IsChecked", "IsVisible", "ItemCount", "ClickAt", "SetCursorPos", "mouse_event", "keybd_event",
    };

    /// <summary>
    /// Types and namespaces the generated class names without qualifying them. A class or method of one of these names would hide it
    /// inside the class, and the test would not compile.
    /// </summary>
    public static IReadOnlyCollection<string> GeneratedTypes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "System", "Microsoft", "FlaUI", "Xunit", "NUnit", "TimeSpan", "Task", "Func", "Exception", "InvalidOperationException", "DateTime",
        "Environment", "IEnumerable", "UIntPtr", "Process", "ProcessStartInfo", "DllImport", "UIA3Automation", "AutomationElement",
        "ConditionFactory", "ConditionBase", "ControlType", "ExpandCollapseState", "ToggleState", "VirtualKeyShort", "Condition",
        "PropertyCondition", "AndCondition", "TreeScope", "InvokePattern", "ExpandCollapsePattern", "SelectionItemPattern", "ValuePattern",
        "TogglePattern", "SelectionPattern", "GridPattern", "Assert", "Is", "Fact", "Test", "TestFixture", "TestClass", "TestMethod",
    };

    // Names the generated test only uses in using directives or after global::, which a namespace part cannot hide.
    private static readonly HashSet<string> NamespaceRoots = new(StringComparer.Ordinal) { "System", "Microsoft", "FlaUI", "Xunit", "NUnit" };

    /// <summary>Why <paramref name="name"/> cannot name a C# class or method; null when it can.</summary>
    /// <param name="what">"class name" or "method name", for the message.</param>
    public static string? IdentifierProblem(string? name, string what)
    {
        if (string.IsNullOrWhiteSpace(name)) return $"Enter a {what}.";
        if (name.Length > MaximumIdentifier) return $"The {what} is longer than {MaximumIdentifier} characters.";
        if (name != name.Trim()) return $"The {what} cannot start or end with a space.";
        if (!IsIdentifierStart(name[0])) return $"The {what} must start with a letter or an underscore.";
        for (int i = 1; i < name.Length; i++)
            if (!IsIdentifierPart(name[i])) return $"'{name[i]}' cannot be part of a {what}. Use letters, digits and underscores.";
        if (Keywords.Contains(name)) return $"'{name}' is a C# keyword. Choose another {what}.";
        if (GeneratedMembers.Contains(name)) return $"The generated test already uses '{name}' for a helper. Choose another {what}.";
        if (GeneratedTypes.Contains(name)) return $"The generated test uses the type '{name}', which a {what} of that name would hide. Choose another {what}.";
        return null;
    }

    /// <summary>The problems with a class and method name together, beside each name's own.</summary>
    public static string? NamesProblem(string? className, string? methodName) =>
        IdentifierProblem(className, "class name") ?? IdentifierProblem(methodName, "method name")
        ?? (string.Equals(className, methodName, StringComparison.Ordinal) ? "The method cannot have the same name as its class." : null);

    private static bool IsIdentifierStart(char c) => c == '_' || char.GetUnicodeCategory(c) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
        or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber;

    private static bool IsIdentifierPart(char c) => IsIdentifierStart(c) || char.GetUnicodeCategory(c) is UnicodeCategory.DecimalDigitNumber
        or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format;

    /// <summary>Whether C# <paramref name="source"/> declares a type named <paramref name="name"/>. Comments are not told apart, so a name only mentioned in one counts too.</summary>
    public static bool DeclaresType(string source, string name)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(name) || source.IndexOf(name, StringComparison.Ordinal) < 0) return false;
        var pattern = @"(?<![\w@])(?:class|struct|interface|enum|record)\s+(?:(?:class|struct)\s+)?@?" + Regex.Escape(name) + @"(?![\w])";
        try
        {
            return Regex.IsMatch(source, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>
    /// An AutomationId for an element that has none: its text and its type in PascalCase, such as SaveButton for a button that reads
    /// "Save", or the type alone. Never one in <paramref name="taken"/>: a number is added until it is free.
    /// </summary>
    /// <param name="elementType">The runtime type's full or simple name.</param>
    public static string ProposeAutomationId(string? elementType, string? text, IEnumerable<string>? taken = null)
    {
        string type = Pascal(SimpleName(elementType));
        if (type.Length == 0) type = "Element";
        string words = Pascal(text);
        if (words.Length > 40) words = words[..40];
        string proposal = words.Length == 0 ? type
            : !IsIdentifierStart(words[0]) ? type + words
            : words.EndsWith(type, StringComparison.Ordinal) ? words : words + type;
        var used = new HashSet<string>(taken ?? [], StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(proposal)) return proposal;
        for (int number = 2; ; number++)
            if (!used.Contains(proposal + number.ToString(CultureInfo.InvariantCulture))) return proposal + number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The environment variable a password step reads, from its field's name: UITEST_ and the name in capitals, such as UITEST_PASSWORD_BOX.</summary>
    public static string ProposeVariable(string? fieldName)
    {
        var builder = new StringBuilder("UITEST_");
        string pascal = Pascal(fieldName);
        if (pascal.Length == 0) return "UITEST_SECRET";
        for (int i = 0; i < pascal.Length && builder.Length < 64; i++)
        {
            char c = pascal[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(pascal[i - 1])) builder.Append('_');
            builder.Append(char.IsLetterOrDigit(c) && c < 128 ? char.ToUpperInvariant(c) : '_');
        }
        return builder.ToString();
    }

    /// <summary>Why a name cannot be an environment variable for a test to read; null when it can.</summary>
    public static string? VariableProblem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Name the environment variable the test reads the password from.";
        if (name.Length > 128) return "The variable name is longer than 128 characters.";
        if (!(char.IsAsciiLetter(name[0]) || name[0] == '_') || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '_')))
            return "Use letters, digits and underscores for the variable, starting with a letter.";
        return null;
    }

    /// <summary>A namespace from a project's name: each part an identifier, so "My App.Tests" becomes My_App.Tests.</summary>
    public static string Namespace(string? name)
    {
        var parts = (name ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries).Select(part =>
        {
            var builder = new StringBuilder();
            foreach (char c in part.Trim()) builder.Append(IsIdentifierPart(c) ? c : '_');
            if (builder.Length == 0) return "";
            if (!IsIdentifierStart(builder[0])) builder.Insert(0, '_');
            string text = builder.ToString();
            // A part named like a type the test uses would hide that type inside the namespace.
            if (GeneratedTypes.Contains(text) && !NamespaceRoots.Contains(text)) text += "_";
            return Keywords.Contains(text) ? "@" + text : text;
        }).Where(part => part.Length > 0).ToArray();
        return parts.Length == 0 ? "UiTests" : string.Join('.', parts);
    }

    private static string SimpleName(string? type)
    {
        if (string.IsNullOrEmpty(type)) return "";
        int cut = Math.Max(type.LastIndexOf('.'), type.LastIndexOf('+'));
        string name = type[(cut + 1)..];
        int generic = name.IndexOf('`');
        return generic > 0 ? name[..generic] : name;
    }

    /// <summary>Words of letters and digits joined in PascalCase: "save as…" is SaveAs. Access-key underscores and other signs are left out.</summary>
    private static string Pascal(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var builder = new StringBuilder();
        bool start = true;
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c) && c < 128)
            {
                builder.Append(start ? char.ToUpperInvariant(c) : c);
                start = false;
            }
            else start = true;
            if (builder.Length >= 64) break;
        }
        return builder.ToString();
    }
}
