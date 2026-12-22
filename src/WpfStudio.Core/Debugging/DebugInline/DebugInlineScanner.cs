namespace WpfStudio.Core.Debugging.DebugInline;

/// <summary>What a <see cref="DebugInlineToken"/> is.</summary>
public enum DebugInlineTokenKind
{
    /// <summary>A name or keyword; its text has no <c>@</c> prefix.</summary>
    Identifier,
    /// <summary>An operator or bracket, such as <c>.</c>, <c>?.</c>, <c>::</c>, <c>=</c>, <c>=&gt;</c>, <c>(</c> or <c>{</c>.</summary>
    Punctuation,
    /// <summary>A number, string or character literal, whatever its content.</summary>
    Literal,
    /// <summary>The start of an interpolation hole, whose content is code.</summary>
    HoleOpen,
    /// <summary>The end of an interpolation hole.</summary>
    HoleClose,
}

/// <summary>One piece of C# code: <paramref name="Line"/> is 1-based; <paramref name="Verbatim"/> marks a name written with <c>@</c>, never a keyword.</summary>
public readonly record struct DebugInlineToken(DebugInlineTokenKind Kind, string Text, int Line, bool Verbatim = false)
{
    public bool Is(string punctuation) => Kind == DebugInlineTokenKind.Punctuation && Text == punctuation;
    public bool IsName(string name) => Kind == DebugInlineTokenKind.Identifier && !Verbatim && Text == name;
}

/// <summary>
/// Splits a stretch of C# into names, punctuation and literals, for finding the variables a line names. Comments, preprocessor
/// lines and the text of string and character literals are skipped (regular, verbatim, raw and UTF-8 strings alike), while the
/// holes of interpolated strings, in every form including raw <c>$$"""</c>, are read as the code they are, up to a format clause.
/// <para>
/// The folding scanner (<c>CSharpFolding</c>) skips literals for brace matching too, but it treats an interpolated string as one
/// literal, holes included, which is right for braces and wrong here: the names in holes are what a reader looks for.
/// </para>
/// It reads each character once (nested strings in holes included), so its work grows with the length of what it reads; the
/// number of characters it looked at is <see cref="Steps"/>.
/// </summary>
public sealed class DebugInlineScanner
{
    /// <summary>Holes in strings in holes in strings: deeper than this, the rest is read as code, which is harmless.</summary>
    private const int DeepestNesting = 32;
    private static readonly string[] TwoCharacterOperators = ["::", "=>", "==", "?.", "??", "!=", "<=", ">=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "&&", "||", "++", "--", "->"];
    private readonly string _text;
    private readonly int _end;
    private readonly List<DebugInlineToken> _tokens = [];
    private int _position, _line, _nesting;
    private bool _lineStart = true;

    private DebugInlineScanner(string text, int start, int end, int line)
    {
        _text = text;
        _position = start;
        _end = end;
        _line = line;
    }

    /// <summary>How many characters were looked at.</summary>
    public int Steps { get; private set; }
    public IReadOnlyList<DebugInlineToken> Tokens => _tokens;

    /// <summary>
    /// Reads <paramref name="text"/> from <paramref name="start"/>, which is at the start of the 1-based <paramref name="line"/>,
    /// up to <paramref name="end"/>. A literal or comment that runs past <paramref name="end"/> ends there.
    /// </summary>
    public static DebugInlineScanner Scan(string text, int start, int end, int line)
    {
        var scanner = new DebugInlineScanner(text, Math.Clamp(start, 0, text.Length), Math.Clamp(end, 0, text.Length), Math.Max(1, line));
        scanner.ScanCode(holeBraces: 0);
        return scanner;
    }

    private char At(int index) => index < _end ? _text[index] : '\0';

    /// <summary>Code, at the top level (<paramref name="holeBraces"/> 0) or in a hole closed by that many braces.</summary>
    private void ScanCode(int holeBraces)
    {
        int depth = 0;
        while (_position < _end)
        {
            Steps++;
            char c = _text[_position];
            if (c == '\n')
            {
                _line++;
                _position++;
                _lineStart = true;
                continue;
            }
            if (c is ' ' or '\t' or '\r' or '\f' or '\v')
            {
                _position++;
                continue;
            }
            bool lineStart = _lineStart;
            _lineStart = false;
            if (lineStart && c == '#' && holeBraces == 0)
            {
                SkipToLineEnd();
                continue;
            }
            if (c == '/' && At(_position + 1) == '/')
            {
                SkipToLineEnd();
                continue;
            }
            if (c == '/' && At(_position + 1) == '*')
            {
                SkipBlockComment();
                continue;
            }
            if (c == '\'')
            {
                SkipCharacter();
                continue;
            }
            if (TryString()) continue;
            if (IsNameStart(c) || (c == '@' && IsNameStart(At(_position + 1))))
            {
                ReadName();
                continue;
            }
            if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(At(_position + 1))))
            {
                ReadNumber();
                continue;
            }
            if (holeBraces > 0)
            {
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']') depth--;
                else if (c == '}')
                {
                    if (depth <= 0)
                    {
                        for (int closed = 0; closed < holeBraces && At(_position) == '}'; closed++)
                        {
                            _position++;
                            Steps++;
                        }
                        Add(DebugInlineTokenKind.HoleClose, "}");
                        return;
                    }
                    depth--;
                }
                else if (c == ':' && depth <= 0 && At(_position + 1) != ':')
                {
                    // A format clause, such as {total:N2}: text up to the closing brace.
                    _position++;
                    while (_position < _end && _text[_position] is not ('}' or '"' or '\n'))
                    {
                        _position++;
                        Steps++;
                    }
                    continue;
                }
            }
            ReadPunctuation();
        }
    }

    private void Add(DebugInlineTokenKind kind, string text) => _tokens.Add(new(kind, text, _line));

    private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';
    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private void ReadName()
    {
        int start = _position, line = _line;
        bool verbatim = _text[_position] == '@';
        if (verbatim)
        {
            _position++;
            start++;
        }
        while (_position < _end && IsNamePart(_text[_position]))
        {
            _position++;
            Steps++;
        }
        _tokens.Add(new(DebugInlineTokenKind.Identifier, _text[start.._position], line, verbatim));
    }

    private void ReadNumber()
    {
        int line = _line;
        _position++;
        while (_position < _end && (IsNamePart(_text[_position]) || (_text[_position] == '.' && char.IsAsciiDigit(At(_position + 1)))))
        {
            _position++;
            Steps++;
        }
        _tokens.Add(new(DebugInlineTokenKind.Literal, "0", line));
    }

    private void ReadPunctuation()
    {
        if (_position + 1 < _end)
        {
            var pair = _text.AsSpan(_position, 2);
            foreach (var candidate in TwoCharacterOperators)
                if (pair.SequenceEqual(candidate))
                {
                    Add(DebugInlineTokenKind.Punctuation, candidate);
                    _position += 2;
                    Steps++;
                    return;
                }
        }
        Add(DebugInlineTokenKind.Punctuation, _text[_position].ToString());
        _position++;
    }

    private void SkipToLineEnd()
    {
        while (_position < _end && _text[_position] != '\n')
        {
            _position++;
            Steps++;
        }
    }

    private void SkipBlockComment()
    {
        _position += 2;
        while (_position < _end)
        {
            Steps++;
            if (_text[_position] == '*' && At(_position + 1) == '/')
            {
                _position += 2;
                return;
            }
            if (_text[_position] == '\n') _line++;
            _position++;
        }
    }

    private void SkipCharacter()
    {
        int line = _line;
        _position++;
        while (_position < _end)
        {
            Steps++;
            char c = _text[_position];
            if (c == '\\')
            {
                _position += 2;
                continue;
            }
            if (c == '\n') break; // Broken text: the literal ends with its line.
            _position++;
            if (c == '\'') break;
        }
        _tokens.Add(new(DebugInlineTokenKind.Literal, "'", line));
    }

    /// <summary>A string literal of any form starting here, read to its end; false when none starts here.</summary>
    private bool TryString()
    {
        int index = _position, dollars = 0;
        bool verbatim = false;
        while (At(index) == '$')
        {
            dollars++;
            index++;
        }
        if (At(index) == '@')
        {
            verbatim = true;
            index++;
            while (dollars == 0 && At(index) == '$')
            {
                dollars++;
                index++;
            }
            if (dollars > 0) while (At(index) == '$') index++; // "@$$" is not C#, but reads as "@$".
        }
        if (At(index) != '"') return false;
        int quotes = 0;
        while (At(index + quotes) == '"') quotes++;
        Steps += index - _position;
        // The literal's token goes first, on the line the string starts on, so the tokens of its holes, which may be on later
        // lines, come after it: tokens are always in line order.
        _tokens.Add(new(DebugInlineTokenKind.Literal, "\"", _line));
        if (verbatim)
        {
            _position = index + 1;
            ReadVerbatim(dollars > 0 ? 1 : 0);
        }
        else if (quotes >= 3)
        {
            _position = index + quotes;
            ReadRaw(quotes, dollars);
        }
        else if (quotes == 2) _position = index + 2; // An empty string.
        else
        {
            _position = index + 1;
            ReadRegular(dollars > 0 ? 1 : 0);
        }
        if (At(_position) is 'u' or 'U' && At(_position + 1) == '8') _position += 2; // A UTF-8 string: "u8" is not a name.
        return true;
    }

    private void ReadRegular(int dollars)
    {
        while (_position < _end)
        {
            Steps++;
            char c = _text[_position];
            if (c == '\\')
            {
                _position += 2;
                continue;
            }
            if (c == '\n') return; // Broken text: a regular string cannot span lines.
            if (c == '"')
            {
                _position++;
                return;
            }
            if (dollars > 0 && TryHole(dollars)) continue;
            _position++;
        }
    }

    private void ReadVerbatim(int dollars)
    {
        while (_position < _end)
        {
            Steps++;
            char c = _text[_position];
            if (c == '"')
            {
                if (At(_position + 1) == '"')
                {
                    _position += 2;
                    continue;
                }
                _position++;
                return;
            }
            if (c == '\n') _line++;
            if (dollars > 0 && TryHole(dollars)) continue;
            _position++;
        }
    }

    private void ReadRaw(int quotes, int dollars)
    {
        while (_position < _end)
        {
            Steps++;
            char c = _text[_position];
            if (c == '"')
            {
                int run = 0;
                while (At(_position + run) == '"') run++;
                _position += run;
                Steps += run - 1;
                if (run >= quotes) return;
                continue;
            }
            if (c == '\n') _line++;
            if (dollars > 0 && TryHole(dollars)) continue;
            _position++;
        }
    }

    /// <summary>
    /// At a brace in an interpolated string. A run of braces shorter than the string's number of dollars is text, as are the
    /// doubled braces of a string with one dollar; otherwise the last <paramref name="dollars"/> braces of the run open a hole,
    /// which is read as code. False when the character here is not an opening brace.
    /// </summary>
    private bool TryHole(int dollars)
    {
        if (_text[_position] == '}')
        {
            // A closing brace in the text: "}}" in a string with one dollar, or any run shorter than a raw string's dollars.
            while (At(_position) == '}')
            {
                _position++;
                Steps++;
            }
            return true;
        }
        if (_text[_position] != '{') return false;
        int run = 0;
        while (At(_position + run) == '{') run++;
        if (dollars == 1 && run >= 2)
        {
            // "{{" is a brace in the text; a third opens a hole after it.
            int literal = run - run % 2;
            _position += literal;
            Steps += literal;
            return true;
        }
        if (run < dollars)
        {
            _position += run;
            Steps += run;
            return true;
        }
        _position += run;
        Steps += run;
        Add(DebugInlineTokenKind.HoleOpen, "{");
        if (_nesting >= DeepestNesting) return true;
        _nesting++;
        try
        {
            ScanCode(dollars);
        }
        finally
        {
            _nesting--;
        }
        return true;
    }
}
