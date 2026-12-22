using System.Text;

namespace WpfStudio.Core.Refactoring;

/// <summary>
/// The C# text rules the change signature form checks as the user types, without a round trip to the language worker:
/// parameter names, type names, and the signature preview. The worker checks everything again before it changes anything.
/// </summary>
public static class SignatureText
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

    private static readonly HashSet<string> PredefinedTypes = new(StringComparer.Ordinal)
    {
        "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int", "uint", "long", "ulong", "short", "ushort", "object", "string", "nint", "nuint", "dynamic"
    };

    /// <summary>Why <paramref name="name"/> cannot name a parameter, or null when it can. A keyword needs its <c>@</c>.</summary>
    public static string? NameProblem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Type a name.";
        var bare = name.StartsWith('@') ? name[1..] : name;
        if (!IsIdentifier(bare)) return $"'{name}' is not a C# name: start with a letter or _, then letters, digits or _.";
        if (!name.StartsWith('@') && Keywords.Contains(bare)) return $"'{name}' is a C# keyword. Write @{name} to use it as a name.";
        return null;
    }

    /// <summary>Why <paramref name="type"/> is not a type as a parameter declaration writes it, or null when it reads as one.</summary>
    public static string? TypeProblem(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return "Choose or type a type.";
        var reader = new TypeReader(type.Trim());
        return reader.Type() && reader.AtEnd ? null : $"'{type.Trim()}' is not a type name. Write it as code does, such as int, string? or List<Customer>.";
    }

    /// <summary>True when <paramref name="text"/> is a C# identifier without its <c>@</c>.</summary>
    public static bool IsIdentifier(string text) =>
        text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') && text.All(c => char.IsLetterOrDigit(c) || c == '_');

    /// <summary>A parameter as its declaration writes it: <c>ref int count = 0</c>.</summary>
    public static string Parameter(string modifiers, string type, string name, string? defaultValue)
    {
        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(modifiers)) text.Append(modifiers.Trim()).Append(' ');
        text.Append(type.Trim()).Append(' ').Append(name.Trim());
        if (!string.IsNullOrWhiteSpace(defaultValue)) text.Append(" = ").Append(defaultValue.Trim());
        return text.ToString();
    }

    /// <summary>The signature as it will read: <c>public void Save(int id, string name)</c>.</summary>
    public static string Preview(string prefix, string open, string close, IEnumerable<string> parameters) =>
        prefix + open + string.Join(", ", parameters) + close;

    /// <summary>A parameter name for the selected expression: its last name in camel case (<c>timeout</c> for <c>Settings.GetTimeout()</c>), <c>text</c> for a string literal, else <c>value</c>.</summary>
    public static string SuggestName(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return "value";
        var text = expression.Trim();
        // A string literal's words are its content, not a name.
        if (text.EndsWith('"')) return "text";
        // The callee of a call, not its arguments.
        var open = text.IndexOf('(', StringComparison.Ordinal);
        if (open > 0 && text.EndsWith(')')) text = text[..open];
        var end = text.Length;
        while (end > 0 && !(char.IsLetterOrDigit(text[end - 1]) || text[end - 1] == '_')) end--;
        var start = end;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) start--;
        var word = text[start..end];
        if (word.StartsWith("Get", StringComparison.Ordinal) && word.Length > 3 && char.IsUpper(word[3])) word = word[3..];
        if (!IsIdentifier(word)) return "value";
        var name = char.ToLowerInvariant(word[0]) + word[1..];
        return Keywords.Contains(name) ? "value" : name;
    }

    /// <summary>A small reader of C# type syntax: names with type arguments, tuples, arrays, nullable and pointer suffixes.</summary>
    private sealed class TypeReader(string text)
    {
        private int _at;

        public bool AtEnd
        {
            get
            {
                Skip();
                return _at == text.Length;
            }
        }

        public bool Type()
        {
            Skip();
            if (Peek('('))
            {
                _at++;
                var elements = 0;
                do
                {
                    if (!Type()) return false;
                    Skip();
                    var mark = _at;
                    if (Identifier() is null) _at = mark;
                    elements++;
                    Skip();
                } while (Take(','));
                if (!Take(')') || elements < 2) return false;
            }
            else if (!Name()) return false;
            while (true)
            {
                Skip();
                if (Take('?') || Take('*')) continue;
                if (Take('['))
                {
                    while (Take(',')) { }
                    if (!Take(']')) return false;
                    continue;
                }
                return true;
            }
        }

        private bool Name()
        {
            var first = Identifier();
            if (first is null) return false;
            if (PredefinedTypes.Contains(first)) return true;
            if (first == "global")
            {
                Skip();
                if (!Take(':') || !Take(':')) return false;
                first = Identifier();
                if (first is null) return false;
            }
            if (Keywords.Contains(first)) return false;
            while (true)
            {
                Skip();
                if (Take('<'))
                {
                    do
                    {
                        if (!Type()) return false;
                        Skip();
                    } while (Take(','));
                    if (!Take('>')) return false;
                    Skip();
                }
                if (!Take('.')) return true;
                var next = Identifier();
                if (next is null || Keywords.Contains(next)) return false;
            }
        }

        private string? Identifier()
        {
            Skip();
            var start = _at;
            if (_at < text.Length && text[_at] == '@') _at++;
            if (_at >= text.Length || !(char.IsLetter(text[_at]) || text[_at] == '_'))
            {
                _at = start;
                return null;
            }
            while (_at < text.Length && (char.IsLetterOrDigit(text[_at]) || text[_at] == '_')) _at++;
            return text[start.._at].TrimStart('@');
        }

        private void Skip()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++;
        }

        private bool Peek(char c) => _at < text.Length && text[_at] == c;

        private bool Take(char c)
        {
            Skip();
            if (!Peek(c)) return false;
            _at++;
            return true;
        }
    }
}
