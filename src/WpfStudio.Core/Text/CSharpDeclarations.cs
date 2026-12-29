namespace WpfStudio.Core.Text;

/// <summary>
/// Finds the declarations that get a lens row from a C# file's text alone, so the editor can leave room for the rows before
/// it first draws the file. The language worker decides which rows there really are, some time later: what is found here must
/// match <c>WorkspaceEngine.LensDeclarations</c>, and a declaration the two disagree on moves the code below it once.
/// <para>
/// This reads tokens, not syntax. Bodies and initializers are skipped by their brackets, so only the headers of types and
/// members are looked at. Of a conditional block only one branch is read, see <see cref="IsAssumedTrue"/>.
/// </para>
/// </summary>
public static partial class CSharpDeclarations
{
    /// <summary>The offsets at which the declarations start, attributes included, in the order of the text.</summary>
    /// <param name="text">The file.</param>
    /// <param name="limit">How many to look for.</param>
    public static IReadOnlyList<int> Find(string text, int limit = int.MaxValue) => [.. FindSpans(text, limit).Select(found => found.Start)];

    /// <summary>
    /// Where the declarations start and end, in the order of the text. The end is after the last brace or semicolon. A type whose
    /// closing brace was not read, because it is missing or the limit came first, goes on to the end of the file.
    /// </summary>
    /// <param name="text">The file.</param>
    /// <param name="limit">How many to look for.</param>
    public static IReadOnlyList<(int Start, int End)> FindSpans(string text, int limit = int.MaxValue)
    {
        var found = new List<(int Start, int End)>();
        var scanner = new Scanner(text);
        // Whether each open brace is the body of a type, and which of those found that is. The others still open are namespaces.
        var bodies = new Stack<(bool IsType, int? Found)>();
        while (found.Count < limit && scanner.Read())
        {
            if (scanner.Is('}'))
            {
                if (bodies.TryPop(out var closed) && closed.Found is { } type) found[type] = (found[type].Start, scanner.End);
                continue;
            }
            if (scanner.Is(';')) continue;
            int start = scanner.Start;
            switch (ReadHeader(ref scanner, inType: bodies.TryPeek(out var body) && body.IsType))
            {
                case Header.Counted:
                    found.Add((start, scanner.End));
                    break;
                case Header.CountedType:
                    bodies.Push((true, found.Count));
                    found.Add((start, text.Length));
                    break;
                case Header.ExtensionBlock:
                    bodies.Push((true, null));
                    break;
                case Header.Namespace:
                    bodies.Push((false, null));
                    break;
            }
        }
        return found;
    }

    /// <summary>
    /// Where the string or character on a line starts and ends that holds an offset, prefix and quotes included, or null. What is
    /// written in braces in an interpolated string belongs to it, other strings among them.
    /// </summary>
    /// <param name="lineStart">Where the line starts, which must not be in a string.</param>
    public static (int Start, int End)? LiteralAround(string text, int lineStart, int offset) => new Scanner(text).LiteralAround(lineStart, offset);

    /// <summary>Where an expression in an interpolated string ends, with its brace. It starts after the opening one.</summary>
    public static int HoleEnd(string text, int start) => new Scanner(text).SkipHole(start);

    /// <summary>The next offset that is neither white space nor in a comment.</summary>
    public static int NextCode(string text, int offset) => new Scanner(text).SkipTrivia(offset);

    private enum Header { Other, Counted, CountedType, ExtensionBlock, Namespace }

    /// <summary>
    /// Reads one declaration, or a statement of a program without a Main, from its first token. Afterwards the scanner is
    /// past it, or just inside its body when that holds declarations too.
    /// </summary>
    private static Header ReadHeader(ref Scanner scanner, bool inType)
    {
        bool observable = false;
        while (scanner.Is('['))
        {
            if (!scanner.SkipAttributes(ref observable)) return Header.Other; // It belongs to the assembly.
            if (!scanner.Read()) return Header.Other;
        }
        // Read up to the first word that is not a modifier. It says what kind of declaration this is.
        while (scanner.IsModifier)
            if (!scanner.Read()) return Header.Other;
        var word = scanner.Word;
        if (word is "namespace")
        {
            while (scanner.Read())
                if (scanner.Is('{')) return Header.Namespace;
                else if (scanner.Is(';')) return Header.Other;
            return Header.Other;
        }
        if (word is "class" or "struct" or "interface" or "enum" || word is "record" && scanner.NextIsWord)
            return ReadType(ref scanner, isEnum: word is "enum");
        if (word is "extension" && inType && scanner.Next is '(' or '<')
            return ReadType(ref scanner, isEnum: false) is Header.CountedType ? Header.ExtensionBlock : Header.Other;
        if (word is "delegate" && scanner.Next != '*') { scanner.SkipStatement(); return Header.Counted; }
        // Outside a type only types are declared. What else stands there are using directives and statements.
        if (!inType) { scanner.SkipStatement(); return Header.Other; }
        return ReadMember(ref scanner, observable);
    }

    private static Header ReadType(ref Scanner scanner, bool isEnum)
    {
        while (scanner.Read())
        {
            if (scanner.Is(';')) return Header.Counted;
            if (scanner.Is('{'))
            {
                if (!isEnum) return Header.CountedType;
                scanner.SkipBrackets();
                return Header.Counted;
            }
            if (scanner.Is('(') || scanner.Is('[')) scanner.SkipBrackets();
        }
        return Header.Counted;
    }

    /// <summary>Methods, constructors, properties and events with accessors count, and a field the Toolkit makes a property of.</summary>
    private static Header ReadMember(ref Scanner scanner, bool observable)
    {
        // A finalizer, an operator and an indexer get no row.
        bool isEvent = scanner.Word is "event", unnamed = scanner.Is('~'), hasParameters = false;
        do
        {
            if (scanner.Is(';')) return hasParameters ? Counted() : Field(oneVariable: true);
            if (scanner.Is('{')) // The body of a method, or the accessors of a property or an event.
            {
                scanner.SkipBrackets();
                if (!hasParameters && scanner.Next == '=') { scanner.Read(); scanner.SkipStatement(); } // The property's initializer.
                return Counted();
            }
            if (scanner.IsArrow) { scanner.SkipStatement(); return Counted(); }
            if (scanner.Is('}')) return Header.Other; // Incomplete code. The brace closes the type, but losing count of it only misses rows.
            if (hasParameters)
            {
                if (scanner.Is('(') || scanner.Is('[')) scanner.SkipBrackets(); // Of a constructor's initializer or a constraint.
                continue;
            }
            if (scanner.Is('=')) return Field(oneVariable: !scanner.SkipStatement());
            if (scanner.Is(',')) { scanner.SkipStatement(); return Field(oneVariable: false); }
            if (scanner.Is('<')) scanner.SkipTypeArguments();
            else if (scanner.Is('[')) scanner.SkipBrackets();
            else if (scanner.Is('('))
            {
                // Parameters follow a name. Other parentheses are a tuple among the types.
                hasParameters = scanner.FollowsName;
                scanner.SkipBrackets();
            }
            else if (scanner.Word is "this") unnamed = true;
            else if (scanner.Word is "operator")
            {
                // What it overloads reads like an assignment or like type arguments, so go straight to what it takes.
                unnamed = hasParameters = true;
                while (scanner.Read() && !scanner.Is('(')) { }
                scanner.SkipBrackets();
            }
        }
        while (scanner.Read());
        return Header.Other;

        Header Counted() => unnamed ? Header.Other : Header.Counted;
        Header Field(bool oneVariable) => observable && oneVariable && !isEvent ? Header.Counted : Header.Other;
    }

    /// <summary>
    /// Whether the code after an <c>#if</c> is taken to be compiled. Only the project knows its symbols, so a branch for
    /// .NET Framework or .NET Standard, or one disabled by hand, is taken to be off and any other to be on.
    /// </summary>
    private static bool IsAssumedTrue(ReadOnlySpan<char> condition)
    {
        condition = condition.Trim();
        bool negated = condition.StartsWith("!");
        if (negated) condition = condition[1..].TrimStart();
        bool off = condition.StartsWith("false") || condition.StartsWith("NETFRAMEWORK") || condition.StartsWith("NETSTANDARD") || condition.StartsWith("NET4");
        return off == negated;
    }

    private ref struct Scanner(string text, int start = 0)
    {
        private readonly string _text = text;
        private int _end = start;
        private char _before;
        private bool _wordBefore;

        /// <summary>Where the current token starts.</summary>
        public int Start { get; private set; } = start;
        /// <summary>Where the current token ends.</summary>
        public readonly int End => _end;
        /// <summary>The current token when it is a keyword or a name; empty for punctuation, a literal and an escaped name.</summary>
        public readonly ReadOnlySpan<char> Word => Start < _text.Length && IsWordStart(_text[Start]) && _text[Start] != '@' ? _text.AsSpan(Start, _end - Start) : default;
        /// <summary>The current token when it is a name, an escaped one without its @; empty otherwise.</summary>
        public readonly string Name => Start < _text.Length && IsWordStart(_text[Start]) && !IsLiteralStart(Start) ? _text[Start.._end].TrimStart('@') : "";
        public readonly bool Is(char punctuation) => _end == Start + 1 && _text[Start] == punctuation;
        public readonly bool IsArrow => _end == Start + 2 && _text[Start] == '=' && _text[Start + 1] == '>';
        public readonly bool IsModifier => Word is "public" or "private" or "protected" or "internal" or "static" or "sealed" or "abstract" or "partial"
            or "readonly" or "ref" or "unsafe" or "new" or "file" or "extern" or "virtual" or "override" or "async" or "volatile" or "required" or "const" or "fixed";
        /// <summary>The current token comes after a name, with or without type arguments.</summary>
        public readonly bool FollowsName => _wordBefore || _before == '>';

        /// <summary>The character the next token starts with, or a null character at the end.</summary>
        public readonly char Next
        {
            get
            {
                var ahead = this;
                return ahead.Read() ? _text[ahead.Start] : '\0';
            }
        }
        public readonly bool NextIsWord => IsWordStart(Next);

        /// <summary>Moves to the next token, past whitespace, comments and directives. False at the end.</summary>
        public bool Read()
        {
            if (_end > Start)
            {
                _before = _text[_end - 1];
                _wordBefore = IsWordStart(_text[Start]) && !IsModifier;
            }
            int index = SkipTrivia(_end);
            Start = index;
            _end = index;
            if (index >= _text.Length) return false;
            char c = _text[index];
            if (IsLiteralStart(index)) _end = SkipLiteral(index);
            else if (IsWordStart(c))
            {
                _end++;
                while (_end < _text.Length && IsWordPart(_text[_end])) _end++;
            }
            else if (char.IsAsciiDigit(c)) while (_end < _text.Length && IsWordPart(_text[_end])) _end++;
            else _end = index + (c == '=' && At(index + 1) is '>' or '=' ? 2 : 1);
            return true;
        }

        /// <summary>Reads an attribute list from its opening bracket to its closing one. False when it is the assembly's or the module's.</summary>
        public bool SkipAttributes(ref bool observable)
        {
            int depth = 0;
            bool first = true, ownedByAssembly = false;
            do
            {
                if (Is('[') || Is('(') || Is('{')) depth++;
                else if ((Is(']') || Is(')') || Is('}')) && --depth == 0) break;
                else if (depth == 1 && !Word.IsEmpty)
                {
                    if (first) ownedByAssembly = Word is "assembly" or "module" && Next == ':';
                    first = false;
                    observable |= Word is "ObservableProperty" or "ObservablePropertyAttribute";
                }
            }
            while (Read());
            return !ownedByAssembly;
        }

        /// <summary>Moves from an opening bracket to the one that closes it.</summary>
        public void SkipBrackets()
        {
            int depth = 0;
            do
            {
                if (Is('(') || Is('[') || Is('{')) depth++;
                else if ((Is(')') || Is(']') || Is('}')) && --depth == 0) return;
            }
            while (Read());
        }

        /// <summary>Moves from the bracket that opens type arguments or parameters to the one that closes them.</summary>
        public void SkipTypeArguments()
        {
            int depth = 0;
            do
            {
                if (Is('<')) depth++;
                else if (Is('>') && --depth == 0) return;
                else if (Is('(') || Is('[')) SkipBrackets();
                else if (Is(';') || Is('{') || Is('}')) return; // Incomplete code.
            }
            while (Read());
        }

        /// <summary>
        /// Moves to the semicolon or the closing brace that ends what the current token is in. True when it declares another
        /// variable on the way: a comma outside brackets, then a name that gets a value or is the last.
        /// </summary>
        public bool SkipStatement()
        {
            // After an equals sign or an arrow a brace belongs to an expression, and the statement goes on after it.
            bool inExpression = false, declaresAnother = false;
            do
            {
                if (Is(';')) return declaresAnother;
                if (Is('=') || IsArrow) inExpression = true;
                if (Is(',')) declaresAnother |= NextIsVariable();
                if (Is('(') || Is('[')) SkipBrackets();
                else if (Is('{')) { SkipBrackets(); if (!inExpression) return declaresAnother; }
                else if (Is('}')) return declaresAnother;
            }
            while (Read());
            return declaresAnother;
        }

        private readonly bool NextIsVariable()
        {
            var ahead = this;
            return ahead.Read() && !ahead.Word.IsEmpty && ahead.Next is '=' or ';';
        }

        private readonly char At(int index) => index < _text.Length ? _text[index] : '\0';
        private static bool IsWordStart(char c) => char.IsLetter(c) || c is '_' or '@';
        private static bool IsWordPart(char c) => char.IsLetterOrDigit(c) || c == '_';

        private readonly int LineEnd(int index)
        {
            int end = _text.IndexOf('\n', index);
            return end < 0 ? _text.Length : end;
        }

        public readonly int SkipTrivia(int index)
        {
            while (index < _text.Length)
            {
                char c = _text[index];
                if (char.IsWhiteSpace(c) || c == '﻿') index++;
                else if (c == '/' && At(index + 1) == '/') index = LineEnd(index);
                else if (c == '/' && At(index + 1) == '*')
                {
                    int close = _text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    index = close < 0 ? _text.Length : close + 2;
                }
                else if (c == '#') index = SkipDirective(index);
                else break;
            }
            return index;
        }

        /// <summary>Past a directive's line and past the code it turns off.</summary>
        private readonly int SkipDirective(int index)
        {
            int end = LineEnd(index);
            var name = Directive(index, out int condition);
            if (name is "if") return IsAssumedTrue(_text.AsSpan(condition, end - condition)) ? end : SkipBranch(end, toEnd: false);
            // The branch before this one was read, so this one is not.
            return name is "elif" or "else" ? SkipBranch(end, toEnd: true) : end;
        }

        /// <summary>From the end of a directive's line to the end of the line where code is read again.</summary>
        private readonly int SkipBranch(int index, bool toEnd)
        {
            for (int depth = 0; index < _text.Length;)
            {
                int line = index + 1, end = line < _text.Length ? LineEnd(line) : _text.Length;
                while (line < end && char.IsWhiteSpace(_text[line])) line++;
                if (line < end && _text[line] == '#')
                {
                    var name = Directive(line, out int condition);
                    if (name is "if") depth++;
                    else if (name is "endif" && depth-- == 0) return end;
                    else if (depth == 0 && !toEnd && (name is "else" || name is "elif" && IsAssumedTrue(_text.AsSpan(condition, end - condition)))) return end;
                }
                index = end;
            }
            return index;
        }

        private readonly ReadOnlySpan<char> Directive(int hash, out int rest)
        {
            int start = hash + 1;
            while (At(start) is ' ' or '\t') start++;
            rest = start;
            while (char.IsLetter(At(rest))) rest++;
            return _text.AsSpan(start, rest - start);
        }

        private readonly bool IsLiteralStart(int index)
        {
            while (At(index) is '$' or '@') index++;
            return At(index) is '"' or '\'';
        }

        public readonly (int Start, int End)? LiteralAround(int index, int offset)
        {
            while (index < offset)
            {
                if (IsLiteralStart(index))
                {
                    int end = SkipLiteral(index);
                    if (end > offset) return (index, end);
                    index = end;
                }
                else if (_text[index] == '/' && At(index + 1) is '/' or '*') index = SkipTrivia(index);
                else index++;
            }
            return null;
        }

        private readonly int SkipLiteral(int index)
        {
            int dollars = 0;
            bool verbatim = false;
            for (; At(index) is '$' or '@'; index++)
                if (_text[index] == '$') dollars++;
                else verbatim = true;
            char quote = _text[index];
            int quotes = 1;
            if (quote == '"')
            {
                while (At(index + quotes) == '"') quotes++;
                if (verbatim) quotes = 1;
                else if (quotes == 2) return index + 2; // An empty string.
                else if (quotes < 3) quotes = 1;
            }
            bool raw = quotes >= 3;
            for (index += quotes; index < _text.Length;)
            {
                char c = _text[index];
                if (c == quote)
                {
                    int run = 1;
                    while (raw && At(index + run) == quote) run++;
                    if (raw ? run >= quotes : !verbatim || At(index + 1) != quote) return index + run;
                    index += raw ? run : 2;
                }
                else if (c == '\\' && !verbatim && !raw) index += 2;
                else if (c == '\n' && !verbatim && !raw) return index; // Unterminated.
                else if (c == '{' && dollars > 0)
                {
                    int run = 1;
                    while (At(index + run) == '{') run++;
                    // Doubled braces are text, and in a raw string so is a run shorter than its dollar signs.
                    index = (raw ? run >= dollars : run % 2 == 1) ? SkipHole(index + run) : index + run;
                }
                else index++;
            }
            return index;
        }

        /// <summary>Past the expression in an interpolated string and the brace that closes it.</summary>
        public readonly int SkipHole(int index)
        {
            for (int depth = 1; index < _text.Length;)
            {
                char c = _text[index];
                if (IsLiteralStart(index)) { index = SkipLiteral(index); continue; }
                if (c == '/' && At(index + 1) is '/' or '*') { index = SkipTrivia(index); continue; } // A comment may hold a brace.
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}' && --depth == 0) return index + 1;
                else if (c == ':' && depth == 1) // A format goes up to the brace.
                {
                    int close = _text.IndexOf('}', index);
                    return close < 0 ? _text.Length : close + 1;
                }
                index++;
            }
            return index;
        }
    }
}
