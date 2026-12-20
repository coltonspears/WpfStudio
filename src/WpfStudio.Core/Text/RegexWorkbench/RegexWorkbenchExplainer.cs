using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text.RegexWorkbench;

/// <summary>
/// One part of a pattern in plain words, with where it is in the pattern and its own parts. <see cref="IsExplained"/> is
/// false for text the explainer did not understand; it is shown as it is, never guessed at.
/// </summary>
public sealed record RegexWorkbenchExplanation(string Text, int Start, int Length, IReadOnlyList<RegexWorkbenchExplanation> Children, bool IsExplained = true)
{
    /// <summary>The tree as indented lines, parents before their parts.</summary>
    public IEnumerable<RegexWorkbenchExplanationLine> Flatten(int depth = 0)
    {
        yield return new(depth, Text, Start, Length, IsExplained);
        foreach (var child in Children)
            foreach (var line in child.Flatten(depth + 1)) yield return line;
    }
}

/// <summary>A line of the explanation as the Explain tab lists it.</summary>
public sealed record RegexWorkbenchExplanationLine(int Depth, string Text, int Start, int Length, bool IsExplained);

/// <summary>
/// Explains a .NET regular expression in plain words. It has its own small parser for the .NET syntax: character classes
/// with ranges, escapes and subtraction; every escape; greedy and lazy quantifiers; capturing, named, non-capturing, atomic,
/// look-around and balancing groups; alternation; anchors; backreferences; inline options, scoped or to the end of the group;
/// comments (and IgnorePatternWhitespace); and conditionals. It only describes; whether the pattern is valid is the engine's
/// call, and whatever the parser does not understand is listed as "not explained" with its text.
/// </summary>
public static class RegexWorkbenchExplainer
{
    /// <summary>The pattern's parts at the top level.</summary>
    public static IReadOnlyList<RegexWorkbenchExplanation> Explain(string pattern, RegexOptions options = RegexOptions.None)
    {
        var (numbers, names) = GroupsOf(pattern, options);
        var parser = new Parser(pattern, options, numbers, names);
        // The explanation is a help, never a reason for the workbench to stop: if the parser trips on something it does not
        // expect, the whole pattern is listed as not explained and the matches are still shown.
        try
        {
            return parser.ParseTop();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or FormatException or OverflowException or IndexOutOfRangeException)
        {
            return [new($"not explained: `{pattern}` (the explanation could not read it)", 0, pattern.Length, [], IsExplained: false)];
        }
    }

    /// <summary>The indented lines of <see cref="Explain"/>.</summary>
    public static IReadOnlyList<RegexWorkbenchExplanationLine> Lines(string pattern, RegexOptions options = RegexOptions.None) =>
        Explain(pattern, options).SelectMany(node => node.Flatten()).ToArray();

    // The engine knows which numbers and names are groups, which decides what \12 and (?(name)…) mean. For an invalid pattern
    // the names are read from the text instead, and the explanation is only as good as the pattern.
    private static (HashSet<int> Numbers, HashSet<string> Names) GroupsOf(string pattern, RegexOptions options)
    {
        try
        {
            var regex = new Regex(pattern, options & ~RegexOptions.NonBacktracking);
            return (regex.GetGroupNumbers().ToHashSet(), regex.GetGroupNames().ToHashSet(StringComparer.Ordinal));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            var names = Regex.Matches(pattern, @"\(\?(?:<|')([A-Za-z_][\w]*)", RegexOptions.None, TimeSpan.FromSeconds(1)).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
            return ([], names);
        }
    }

    private struct Flags
    {
        public bool IgnoreCase, Multiline, Singleline, ExplicitCapture, IgnoreWhitespace;
    }

    private sealed class Parser(string pattern, RegexOptions options, HashSet<int> groupNumbers, HashSet<string> groupNames)
    {
        private readonly string _p = pattern;
        private int _pos;
        private int _nextGroup = 1;

        private Flags _flags = new()
        {
            IgnoreCase = (options & RegexOptions.IgnoreCase) != 0, Multiline = (options & RegexOptions.Multiline) != 0,
            Singleline = (options & RegexOptions.Singleline) != 0, ExplicitCapture = (options & RegexOptions.ExplicitCapture) != 0,
            IgnoreWhitespace = (options & RegexOptions.IgnorePatternWhitespace) != 0,
        };

        private bool AtEnd => _pos >= _p.Length;
        private char Peek(int ahead = 0) => _pos + ahead < _p.Length ? _p[_pos + ahead] : '\0';

        public IReadOnlyList<RegexWorkbenchExplanation> ParseTop()
        {
            var result = new List<RegexWorkbenchExplanation>();
            while (true)
            {
                result.AddRange(ParseAlternation());
                if (AtEnd) break;
                // A ')' with no group to close: the engine refuses it; here it is named and the rest goes on.
                result.Add(NotExplained(_pos, 1));
                _pos++;
            }
            return result;
        }

        // ------------------------------------------------------------------ Alternation and sequences

        /// <summary>Up to the ')' that closes the current group or the end: one branch's parts, or one "either" node.</summary>
        private List<RegexWorkbenchExplanation> ParseAlternation()
        {
            var start = _pos;
            var branches = new List<(int Start, List<RegexWorkbenchExplanation> Items)> { (_pos, ParseSequence()) };
            while (Peek() == '|' && !AtEnd)
            {
                _pos++;
                branches.Add((_pos, ParseSequence()));
            }
            if (branches.Count == 1) return branches[0].Items;
            var children = branches.Select((branch, index) => Container(index == 0 ? "either" : "or", branch.Start,
                index + 1 < branches.Count ? branches[index + 1].Start - 1 : _pos, branch.Items, emptyText: "nothing (an empty match)")).ToList();
            return [new($"one of {branches.Count} alternatives, tried in order:", start, _pos - start, children)];
        }

        private List<RegexWorkbenchExplanation> ParseSequence()
        {
            var items = new List<RegexWorkbenchExplanation>();
            var literal = new StringBuilder();
            var literalStart = -1;
            var literalEnd = 0;
            void Flush()
            {
                if (literal.Length == 0) return;
                items.Add(Literal(literal.ToString(), literalStart, literalEnd - literalStart));
                literal.Clear();
            }

            while (!AtEnd)
            {
                if (SkipIgnorable(items, Flush)) continue;
                var c = Peek();
                if (c is '|' or ')') break;
                var start = _pos;
                var atom = ParseAtom(out var literalChar);
                var quantified = TryQuantifier(start, atom);
                if (quantified is null && literalChar is { } ch)
                {
                    if (literal.Length == 0) literalStart = start;
                    literal.Append(ch);
                    literalEnd = _pos;
                    continue;
                }
                Flush();
                items.Add(quantified ?? atom);
            }
            Flush();
            return items;
        }

        /// <summary>Whitespace and # comments under IgnorePatternWhitespace, and (?#…) comments. True when something was skipped.</summary>
        private bool SkipIgnorable(List<RegexWorkbenchExplanation> items, Action flush)
        {
            if (_flags.IgnoreWhitespace)
            {
                if (char.IsWhiteSpace(Peek()))
                {
                    _pos++;
                    return true;
                }
                if (Peek() == '#')
                {
                    flush();
                    var start = _pos;
                    while (!AtEnd && Peek() != '\n') _pos++;
                    var text = _p[(start + 1).._pos].Trim();
                    items.Add(new(text.Length == 0 ? "a comment" : $"a comment: {text}", start, _pos - start, []));
                    return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------ Atoms

        /// <summary>One atom. A plain character comes back in <paramref name="literal"/> as well, so runs of them read as text.</summary>
        private RegexWorkbenchExplanation ParseAtom(out char? literal)
        {
            literal = null;
            var start = _pos;
            var c = Peek();
            switch (c)
            {
                case '.':
                    _pos++;
                    return Leaf(_flags.Singleline ? "any character" : "any character except a line feed (\\n)", start);
                case '^':
                    _pos++;
                    return Leaf(_flags.Multiline ? "the start of a line" : "the start of the text", start);
                case '$':
                    _pos++;
                    return Leaf(_flags.Multiline ? "the end of a line (before a \\n, or at the end of the text)" : "the end of the text, or just before a \\n that ends it", start);
                case '[':
                    return ParseClass();
                case '(':
                    return ParseGroup();
                case '\\':
                    return ParseEscape(out literal);
                case '*' or '+' or '?':
                    _pos++;
                    return NotExplained(start, 1, "a quantifier with nothing before it to repeat");
                case '{' when QuantifierLength(_pos) > 0:
                    var length = QuantifierLength(_pos);
                    _pos += length;
                    return NotExplained(start, length, "a quantifier with nothing before it to repeat");
                default:
                    _pos++;
                    literal = c;
                    return Literal(c.ToString(), start, 1);
            }
        }

        private RegexWorkbenchExplanation ParseEscape(out char? literal)
        {
            literal = null;
            var start = _pos;
            _pos++; // backslash
            if (AtEnd) return NotExplained(start, 1, "a backslash at the end of the pattern");
            var c = Peek();
            _pos++;
            switch (c)
            {
                case 'b':
                    return Leaf("a word boundary (between a word character and something else)", start);
                case 'B':
                    return Leaf("a position that is not a word boundary", start);
                case 'A':
                    return Leaf("the start of the text", start);
                case 'Z':
                    return Leaf("the end of the text, or just before a \\n that ends it", start);
                case 'z':
                    return Leaf("the very end of the text", start);
                case 'G':
                    return Leaf("the place where the previous match ended", start);
                case 'k':
                    return ParseNamedBackreference(start);
                case >= '1' and <= '9':
                    {
                        var digitsStart = _pos - 1;
                        while (char.IsAsciiDigit(Peek())) _pos++;
                        // Too many digits for an int is never a group; the engine says what is wrong with it.
                        if (!int.TryParse(_p.AsSpan(digitsStart, _pos - digitsStart), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                            return NotExplained(start, _pos - start);
                        if (groupNumbers.Contains(number) || (_pos - digitsStart == 1 && groupNumbers.Count == 0))
                            return Leaf($"the same text that group {number} last captured (a backreference)", start);
                        return NotExplained(start, _pos - start);
                    }
            }
            _pos = start;
            var single = ParseCharacterEscape(inClass: false);
            if (single.Character is { } ch && single.Class is null && !char.IsControl(ch) && !IsSpecialWhitespace(ch)) literal = ch;
            return single.Node;
        }

        private RegexWorkbenchExplanation ParseNamedBackreference(int start)
        {
            var open = Peek();
            var close = open switch { '<' => '>', '\'' => '\'', _ => '\0' };
            if (close == '\0') return NotExplained(start, _pos - start);
            var end = _p.IndexOf(close, _pos + 1);
            if (end < 0)
            {
                _pos = _p.Length;
                return NotExplained(start, _pos - start);
            }
            var name = _p[(_pos + 1)..end];
            _pos = end + 1;
            return int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? Leaf($"the same text that group {number} last captured (a backreference)", start)
                : Leaf($"the same text that the group named `{name}` last captured (a backreference)", start);
        }

        private readonly record struct Escaped(RegexWorkbenchExplanation Node, char? Character, string? Class);

        /// <summary>
        /// An escape that stands for one character or a class of characters, inside or outside [ ]: \d \w \s \p{…}, \n \t and
        /// friends, \x41 \u0041 \0101 \cA, and an escaped punctuation character. \b inside a class is a backspace.
        /// </summary>
        private Escaped ParseCharacterEscape(bool inClass)
        {
            var start = _pos;
            if (_pos + 1 >= _p.Length)
            {
                _pos = _p.Length;
                return new(NotExplained(start, _pos - start, "a backslash at the end of the pattern"), null, null);
            }
            _pos++; // backslash
            var c = Peek();
            _pos++;
            static string Class(string text) => text;
            switch (c)
            {
                case 'd':
                    return new(Leaf("a digit", start), null, Class("a digit"));
                case 'D':
                    return new(Leaf("any character except a digit", start), null, Class("any character except a digit"));
                case 'w':
                    return new(Leaf("a word character (a letter, a digit or _)", start), null, Class("a word character"));
                case 'W':
                    return new(Leaf("any character except a word character", start), null, Class("any character except a word character"));
                case 's':
                    return new(Leaf("a whitespace character", start), null, Class("whitespace"));
                case 'S':
                    return new(Leaf("any character except whitespace", start), null, Class("any character except whitespace"));
                case 'p' or 'P':
                    {
                        if (Peek() != '{') return new(NotExplained(start, _pos - start), null, null);
                        var end = _p.IndexOf('}', _pos);
                        if (end < 0)
                        {
                            _pos = _p.Length;
                            return new(NotExplained(start, _pos - start), null, null);
                        }
                        var name = _p[(_pos + 1)..end];
                        _pos = end + 1;
                        var text = (c == 'P' ? "any character not in " : "a character in ") + UnicodeName(name);
                        return new(Leaf(text, start), null, Class(text));
                    }
                case 'b' when inClass:
                    return Character('\b', "a backspace (\\b)");
                case 'n':
                    return Character('\n', "a line feed (\\n)");
                case 'r':
                    return Character('\r', "a carriage return (\\r)");
                case 't':
                    return Character('\t', "a tab (\\t)");
                case 'f':
                    return Character('\f', "a form feed (\\f)");
                case 'v':
                    return Character('\v', "a vertical tab (\\v)");
                case 'e':
                    return Character('\u001B', "an escape character (\\e)");
                case 'a':
                    return Character('\a', "a bell character (\\a)");
                case 'x':
                    return Hex(2);
                case 'u':
                    return Hex(4);
                case 'c':
                    {
                        var letter = char.ToUpperInvariant(Peek());
                        if (letter is < '@' or > '_') return new(NotExplained(start, _pos - start), null, null);
                        _pos++;
                        var value = (char)(letter - '@');
                        return new(Leaf($"the control character Ctrl+{letter} (U+{(int)value:X4})", start), value, null);
                    }
                case '0':
                    {
                        var digitsStart = _pos;
                        while (_pos - digitsStart < 2 && Peek() is >= '0' and <= '7') _pos++;
                        var value = (char)Convert.ToInt32("0" + _p[digitsStart.._pos], 8);
                        return new(Leaf($"the character U+{(int)value:X4} (octal \\{_p[(start + 1).._pos]})", start), value, null);
                    }
                case >= '1' and <= '9' when inClass:
                    {
                        // Inside [ ] a backslash and digits is an octal character.
                        var digitsStart = _pos - 1;
                        while (_pos - digitsStart < 3 && Peek() is >= '0' and <= '7') _pos++;
                        var digits = _p[digitsStart.._pos];
                        if (digits.Any(digit => digit > '7')) return new(NotExplained(start, _pos - start), null, null);
                        var value = (char)Convert.ToInt32(digits, 8);
                        return new(Leaf($"the character U+{(int)value:X4} (octal \\{digits})", start), value, null);
                    }
                default:
                    if (char.IsLetterOrDigit(c)) return new(NotExplained(start, _pos - start), null, null);
                    return new(Literal(c.ToString(), start, 2), c, null);
            }

            Escaped Character(char value, string text) => new(Leaf(text, start), value, null);
            Escaped Hex(int digits)
            {
                if (_pos + digits > _p.Length || !_p.AsSpan(_pos, digits).ToString().All(char.IsAsciiHexDigit))
                    return new(NotExplained(start, _pos - start), null, null);
                var value = (char)int.Parse(_p.AsSpan(_pos, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                _pos += digits;
                var shown = char.IsControl(value) || char.IsWhiteSpace(value) ? "" : $"`{value}` ";
                return new(Leaf($"the character {shown}(U+{(int)value:X4})", start), value, null);
            }
        }

        // ------------------------------------------------------------------ Character classes

        private RegexWorkbenchExplanation ParseClass()
        {
            var start = _pos;
            var (text, ok) = ParseClassBody();
            if (ok) return Leaf(text, start);
            // Not understood: the whole class, up to its ']', is listed as it is.
            _pos = start + 1;
            while (!AtEnd && Peek() != ']') _pos += Peek() == '\\' ? 2 : 1;
            _pos = Math.Min(_p.Length, _pos + 1);
            return NotExplained(start, _pos - start);
        }

        /// <summary>From '[' to its ']': the class in words, and false when it does not close.</summary>
        private (string Text, bool Ok) ParseClassBody()
        {
            _pos++; // [
            var negated = Peek() == '^';
            if (negated) _pos++;
            var parts = new List<string>();
            var first = true;
            string? subtracted = null;
            while (true)
            {
                if (AtEnd) return ("", false);
                var c = Peek();
                if (c == ']' && !first)
                {
                    _pos++;
                    break;
                }
                first = false;
                if (c == '-' && Peek(1) == '[' && parts.Count > 0)
                {
                    _pos++;
                    if (_depth >= MaxDepth) return ("", false);
                    _depth++;
                    var (inner, ok) = ParseClassBody();
                    _depth--;
                    if (!ok) return ("", false);
                    subtracted = inner;
                    if (Peek() != ']') return ("", false);
                    _pos++;
                    break;
                }
                var (low, lowText, lowClass) = ClassCharacter();
                if (lowClass is not null)
                {
                    parts.Add(lowClass);
                    continue;
                }
                if (low is null) return ("", false);
                if (Peek() == '-' && Peek(1) != ']' && Peek(1) != '\0' && Peek(1) != '[')
                {
                    _pos++;
                    var (high, highText, highClass) = ClassCharacter();
                    if (high is null || highClass is not null) return ("", false);
                    parts.Add(RangeText(low.Value, high.Value, lowText, highText));
                    continue;
                }
                parts.Add(lowText);
            }

            string text;
            if (parts.Count == 1 && !negated && subtracted is null)
                text = !parts[0].StartsWith('`') ? parts[0] : parts[0].Contains(" to ", StringComparison.Ordinal) ? "a character from " + parts[0] : "the character " + parts[0];
            else
                text = (negated ? "any character except " : "one of: ") + JoinOr(parts);
            if (subtracted is not null) text += ", but not " + subtracted;
            return (text, true);
        }

        /// <summary>One character of a class (with how to show it), or a class escape such as \d (with its words).</summary>
        private (char? Character, string Text, string? Class) ClassCharacter()
        {
            if (Peek() == '\\')
            {
                var start = _pos;
                if (_pos + 1 >= _p.Length)
                {
                    _pos = _p.Length;
                    return (null, "", null);
                }
                var escaped = ParseCharacterEscape(inClass: true);
                if (escaped.Class is not null) return (null, "", escaped.Class);
                if (escaped.Character is not { } value || !escaped.Node.IsExplained)
                {
                    _pos = Math.Max(_pos, start + 1);
                    return (null, "", null);
                }
                // \t, \b and friends keep their names; a character written as \x41 is shown as itself.
                return (value, char.IsControl(value) || IsSpecialWhitespace(value) ? escaped.Node.Text : Show(value), null);
            }
            var c = Peek();
            _pos++;
            return (c, Show(c), null);
        }

        private static string RangeText(char low, char high, string lowText, string highText) => (low, high) switch
        {
            ('a', 'z') => "a lowercase letter a–z",
            ('A', 'Z') => "an uppercase letter A–Z",
            ('0', '9') => "a digit 0–9",
            _ => $"{lowText} to {highText}",
        };

        // ------------------------------------------------------------------ Groups

        /// <summary>Groups nested deeper than this are listed as not explained, so a pathological pattern cannot exhaust the stack.</summary>
        private const int MaxDepth = 64;
        private int _depth;

        private RegexWorkbenchExplanation ParseGroup()
        {
            if (_depth >= MaxDepth) return SkipGroup(_pos);
            _depth++;
            try
            {
                return ParseGroupCore();
            }
            finally
            {
                _depth--;
            }
        }

        private RegexWorkbenchExplanation ParseGroupCore()
        {
            var start = _pos;
            _pos++; // (
            if (Peek() != '?')
            {
                if (_flags.ExplicitCapture) return GroupBody(start, "a group (not captured, because of ExplicitCapture)");
                var number = _nextGroup++;
                return GroupBody(start, $"group {number}, captured");
            }
            _pos++; // ?
            var c = Peek();
            switch (c)
            {
                case ':':
                    _pos++;
                    return GroupBody(start, "a group (not captured)");
                case '=':
                    _pos++;
                    return GroupBody(start, "followed by (look-ahead, not part of the match)");
                case '!':
                    _pos++;
                    return GroupBody(start, "not followed by (negative look-ahead)");
                case '>':
                    _pos++;
                    return GroupBody(start, "an atomic group (once it has matched, it is never tried again another way)");
                case '#':
                    {
                        var end = _p.IndexOf(')', _pos);
                        if (end < 0)
                        {
                            _pos = _p.Length;
                            return NotExplained(start, _pos - start);
                        }
                        var text = _p[(_pos + 1)..end].Trim();
                        _pos = end + 1;
                        return new(text.Length == 0 ? "a comment" : $"a comment: {text}", start, _pos - start, []);
                    }
                case '(':
                    return ParseConditional(start);
                case '<' when Peek(1) == '=':
                    _pos += 2;
                    return GroupBody(start, "preceded by (look-behind, not part of the match)");
                case '<' when Peek(1) == '!':
                    _pos += 2;
                    return GroupBody(start, "not preceded by (negative look-behind)");
                case '<' or '\'':
                    {
                        var close = c == '<' ? '>' : '\'';
                        var end = _p.IndexOf(close, _pos + 1);
                        if (end < 0)
                        {
                            _pos = _p.Length;
                            return NotExplained(start, _pos - start);
                        }
                        var name = _p[(_pos + 1)..end];
                        _pos = end + 1;
                        return NamedGroup(start, name);
                    }
                default:
                    return InlineOptions(start);
            }
        }

        private RegexWorkbenchExplanation NamedGroup(int start, string name)
        {
            var dash = name.IndexOf('-', StringComparison.Ordinal);
            if (dash < 0)
            {
                if (!IsGroupName(name)) return SkipGroup(start);
                return int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                    ? GroupBody(start, $"group {number}, captured")
                    : GroupBody(start, $"a group named `{name}`");
            }
            var (captured, popped) = (name[..dash], name[(dash + 1)..]);
            if ((captured.Length > 0 && !IsGroupName(captured)) || !IsGroupName(popped)) return SkipGroup(start);
            return captured.Length == 0
                ? GroupBody(start, $"a balancing group: drops the last capture of `{popped}` (fails when it has none)")
                : GroupBody(start, $"a balancing group: drops the last capture of `{popped}` and captures as `{captured}` the text between that capture and here");
        }

        private static bool IsGroupName(string name) => name.Length > 0 && name.All(ch => char.IsLetterOrDigit(ch) || ch == '_');

        /// <summary>(?imnsx-imnsx) for the rest of the group, or (?imnsx-imnsx: … ) for its own body.</summary>
        private RegexWorkbenchExplanation InlineOptions(int start)
        {
            var on = new List<char>();
            var off = new List<char>();
            var turningOff = false;
            while (!AtEnd)
            {
                var c = Peek();
                if (c == '-' && !turningOff)
                {
                    turningOff = true;
                    _pos++;
                    continue;
                }
                if ("imnsx".Contains(c, StringComparison.Ordinal))
                {
                    (turningOff ? off : on).Add(c);
                    _pos++;
                    continue;
                }
                break;
            }
            if (on.Count + off.Count == 0 || (Peek() != ')' && Peek() != ':')) return SkipGroup(start);
            var words = OptionWords(on, off);
            if (Peek() == ')')
            {
                _pos++;
                Apply(ref _flags, on, off);
                return new($"from here to the end of the enclosing group: {words}", start, _pos - start, []);
            }
            _pos++; // :
            var saved = _flags;
            Apply(ref _flags, on, off);
            var node = GroupBody(start, $"a group (not captured) where {words}", restoreFlags: saved);
            return node;
        }

        private static string OptionWords(List<char> on, List<char> off)
        {
            static string Name(char option) => option switch
            {
                'i' => "case is ignored", 'm' => "^ and $ match at line breaks", 'n' => "plain ( ) groups do not capture",
                's' => "the dot matches \\n too", _ => "whitespace and # comments in the pattern are ignored",
            };
            static string Negated(char option) => option switch
            {
                'i' => "case matters", 'm' => "^ and $ match only at the ends of the text", 'n' => "plain ( ) groups capture",
                's' => "the dot does not match \\n", _ => "whitespace in the pattern counts",
            };
            return JoinAnd(on.Select(Name).Concat(off.Select(Negated)).ToList());
        }

        private static void Apply(ref Flags flags, List<char> on, List<char> off)
        {
            foreach (var (option, value) in on.Select(option => (option, true)).Concat(off.Select(option => (option, false))))
            {
                switch (option)
                {
                    case 'i':
                        flags.IgnoreCase = value;
                        break;
                    case 'm':
                        flags.Multiline = value;
                        break;
                    case 'n':
                        flags.ExplicitCapture = value;
                        break;
                    case 's':
                        flags.Singleline = value;
                        break;
                    case 'x':
                        flags.IgnoreWhitespace = value;
                        break;
                }
            }
        }

        /// <summary>(?(name)yes|no), (?(number)yes|no), or (?(expression)yes|no), where the expression is a look-ahead.</summary>
        private RegexWorkbenchExplanation ParseConditional(int start)
        {
            var conditionStart = _pos; // the inner (
            var conditionEnd = MatchingParen(conditionStart);
            if (conditionEnd < 0)
            {
                _pos = _p.Length;
                return NotExplained(start, _pos - start);
            }
            var inner = _p[(conditionStart + 1)..conditionEnd];
            string condition;
            RegexWorkbenchExplanation? test = null;
            if (int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                condition = $"if group {number} has captured something";
                _pos = conditionEnd + 1;
            }
            else if (IsGroupName(inner) && groupNames.Contains(inner))
            {
                condition = $"if the group named `{inner}` has captured something";
                _pos = conditionEnd + 1;
            }
            else
            {
                _pos = conditionStart;
                if (Peek(1) == '?') test = ParseGroup();
                else
                {
                    _pos++;
                    var saved = _flags;
                    var items = ParseAlternation();
                    _flags = saved;
                    if (Peek() != ')') return NotExplained(start, _pos - start);
                    _pos++;
                    test = Container("followed by (look-ahead, not part of the match)", conditionStart, _pos, items);
                }
                condition = "if the text here matches the test";
            }

            var bodyStart = _pos;
            var savedFlags = _flags;
            var yes = ParseSequence();
            var yesEnd = _pos;
            List<RegexWorkbenchExplanation>? no = null;
            if (Peek() == '|')
            {
                _pos++;
                no = ParseSequence();
            }
            _flags = savedFlags;
            if (Peek() != ')')
            {
                _pos = _p.Length;
                return NotExplained(start, _pos - start);
            }
            _pos++;
            var children = new List<RegexWorkbenchExplanation>();
            if (test is not null) children.Add(test with { Text = "the test: " + test.Text });
            children.Add(Container("then", bodyStart, yesEnd, yes, emptyText: "nothing (an empty match)"));
            children.Add(no is null ? new("otherwise: nothing (an empty match)", yesEnd, 0, []) : Container("otherwise", yesEnd + 1, _pos - 1, no, emptyText: "nothing (an empty match)"));
            return new($"a conditional: {condition}", start, _pos - start, children);
        }

        /// <summary>The body of a group whose opening has been read: its parts up to the ')'.</summary>
        private RegexWorkbenchExplanation GroupBody(int start, string text, Flags? restoreFlags = null)
        {
            var saved = restoreFlags ?? _flags;
            var items = ParseAlternation();
            _flags = saved;
            if (Peek() != ')') return new($"{text} (never closed)", start, _pos - start, items, IsExplained: false);
            _pos++;
            return Container(text, start, _pos, items, emptyText: "nothing (an empty match)");
        }

        /// <summary>A group whose kind is not understood: the whole group is listed as not explained.</summary>
        private RegexWorkbenchExplanation SkipGroup(int start)
        {
            var end = MatchingParen(start);
            _pos = end < 0 ? _p.Length : end + 1;
            return NotExplained(start, _pos - start);
        }

        /// <summary>The ')' that closes the '(' at <paramref name="open"/>, skipping escapes and classes; -1 when there is none.</summary>
        private int MatchingParen(int open)
        {
            var depth = 0;
            for (var i = open; i < _p.Length; i++)
            {
                switch (_p[i])
                {
                    case '\\':
                        i++;
                        break;
                    case '[':
                        i++;
                        if (i < _p.Length && _p[i] == '^') i++;
                        if (i < _p.Length && _p[i] == ']') i++;
                        while (i < _p.Length && _p[i] != ']')
                        {
                            if (_p[i] == '\\') i++;
                            i++;
                        }
                        break;
                    case '(':
                        depth++;
                        break;
                    case ')':
                        if (--depth == 0) return i;
                        break;
                }
            }
            return -1;
        }

        // ------------------------------------------------------------------ Quantifiers

        private RegexWorkbenchExplanation? TryQuantifier(int atomStart, RegexWorkbenchExplanation atom)
        {
            var before = _pos;
            if (_flags.IgnoreWhitespace) while (char.IsWhiteSpace(Peek())) _pos++;
            var c = Peek();
            string words;
            int length;
            switch (c)
            {
                case '*':
                    words = "zero or more of";
                    length = 1;
                    break;
                case '+':
                    words = "one or more of";
                    length = 1;
                    break;
                case '?':
                    words = "optionally";
                    length = 1;
                    break;
                case '{' when QuantifierLength(_pos) is > 0 and var braces:
                    words = BraceWords(_p.Substring(_pos + 1, braces - 2));
                    length = braces;
                    break;
                default:
                    _pos = before;
                    return null;
            }
            // A quantifier after something not understood is left alone; it is listed as not explained in its turn.
            if (!atom.IsExplained)
            {
                _pos = before;
                return null;
            }
            _pos += length;
            var lazy = false;
            if (Peek() == '?')
            {
                lazy = true;
                _pos++;
            }
            var lazyWords = lazy ? ", lazily (as few as possible)" : "";
            if (atom.Children.Count == 0)
                return new($"{words}: {atom.Text}{lazyWords}", atomStart, _pos - atomStart, []);
            return new($"{words}{(lazy ? ", lazily (as few as possible)," : "")}:", atomStart, _pos - atomStart, [atom]);
        }


        /// <summary>The length of {n}, {n,} or {n,m} at <paramref name="at"/>, or 0 when the brace is a plain character.</summary>
        private int QuantifierLength(int at)
        {
            if (at >= _p.Length || _p[at] != '{') return 0;
            var i = at + 1;
            var digits = i;
            while (i < _p.Length && char.IsAsciiDigit(_p[i])) i++;
            if (i == digits) return 0;
            if (i < _p.Length && _p[i] == ',')
            {
                i++;
                while (i < _p.Length && char.IsAsciiDigit(_p[i])) i++;
            }
            return i < _p.Length && _p[i] == '}' ? i + 1 - at : 0;
        }

        private static string BraceWords(string inside)
        {
            var comma = inside.IndexOf(',', StringComparison.Ordinal);
            if (comma < 0) return $"exactly {inside} of";
            var (low, high) = (inside[..comma], inside[(comma + 1)..]);
            if (high.Length == 0) return $"{low} or more of";
            return low == "0" && high == "1" ? "optionally" : $"between {low} and {high} of";
        }

        // ------------------------------------------------------------------ Wording helpers

        private RegexWorkbenchExplanation Leaf(string text, int start) => new(text, start, _pos - start, []);

        private static RegexWorkbenchExplanation Literal(string text, int start, int length)
        {
            if (text.Length == 1) return new(text == " " ? "a space" : $"the character {Show(text[0])}", start, length, []);
            return new($"the text `{text}`", start, length, []);
        }

        /// <summary>Text the explainer does not understand, shown as it is, with the reason when there is a plain one.</summary>
        private RegexWorkbenchExplanation NotExplained(int start, int length, string? why = null)
        {
            length = Math.Clamp(length, 0, _p.Length - start);
            var text = $"not explained: `{_p.Substring(start, length)}`" + (why is null ? "" : $" ({why})");
            return new(text, start, length, [], IsExplained: false);
        }

        /// <summary>
        /// A node for a group or branch: with one simple part, the part is said on the same line ("a group named `year`:
        /// exactly 4 of: a digit"); otherwise the parts are listed under it.
        /// </summary>
        private static RegexWorkbenchExplanation Container(string text, int start, int end, List<RegexWorkbenchExplanation> items, string emptyText = "nothing")
        {
            if (items.Count == 0) return new($"{text}: {emptyText}", start, end - start, []);
            if (items.Count == 1 && items[0].Children.Count == 0 && items[0].IsExplained) return new($"{text}: {items[0].Text}", start, end - start, []);
            return new($"{text}:", start, end - start, items);
        }

        private static string Show(char c) => c switch
        {
            ' ' => "a space",
            '\n' => "a line feed (\\n)",
            '\r' => "a carriage return (\\r)",
            '\t' => "a tab (\\t)",
            '`' => "a backtick",
            _ when char.IsControl(c) || char.IsWhiteSpace(c) => $"U+{(int)c:X4}",
            _ => $"`{c}`",
        };

        private static bool IsSpecialWhitespace(char c) => char.IsWhiteSpace(c) && c != ' ';

        private static string JoinOr(List<string> parts) => parts.Count switch
        {
            0 => "nothing",
            1 => parts[0],
            _ => string.Join(", ", parts.Take(parts.Count - 1)) + " or " + parts[^1],
        };

        private static string JoinAnd(List<string> parts) => parts.Count switch
        {
            0 => "nothing changes",
            1 => parts[0],
            _ => string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1],
        };

        private static string UnicodeName(string name)
        {
            if (name.StartsWith("Is", StringComparison.Ordinal)) return $"the Unicode block {name[2..]}";
            var known = name switch
            {
                "L" => "letters", "Lu" => "uppercase letters", "Ll" => "lowercase letters", "Lt" => "titlecase letters",
                "Lm" => "modifier letters", "Lo" => "other letters", "M" => "marks", "Mn" => "non-spacing marks",
                "Mc" => "spacing marks", "Me" => "enclosing marks", "N" => "numbers", "Nd" => "decimal digits",
                "Nl" => "letter numbers", "No" => "other numbers", "P" => "punctuation", "Pc" => "connector punctuation",
                "Pd" => "dashes", "Ps" => "opening punctuation", "Pe" => "closing punctuation", "Pi" => "opening quotes",
                "Pf" => "closing quotes", "Po" => "other punctuation", "S" => "symbols", "Sm" => "math symbols",
                "Sc" => "currency symbols", "Sk" => "modifier symbols", "So" => "other symbols", "Z" => "separators",
                "Zs" => "space separators", "Zl" => "line separators", "Zp" => "paragraph separators", "C" => "other characters",
                "Cc" => "control characters", "Cf" => "format characters", "Cs" => "surrogates", "Co" => "private use characters",
                "Cn" => "unassigned code points", _ => null,
            };
            return known is null ? $"the Unicode category {name}" : $"the Unicode category {name} ({known})";
        }
    }
}
