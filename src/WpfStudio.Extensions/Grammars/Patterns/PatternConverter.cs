using System.Globalization;
using System.Text;

namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// Writes the patterns of grammars, which are made for the Oniguruma library, in the way of .NET.
/// </summary>
internal sealed class PatternConverter
{
    private const string Never = "(?!)";
    private const string Kept = "\\K";
    private const char GivesNothingBack = '+';
    private const int DeepestCall = 4;
    private const int LongestPattern = 2_000_000;

    private readonly PatternCursor _cursor;
    private readonly PatternGroups _groups;
    private readonly PatternPlace _place;
    private readonly int _depth;
    private bool _ignoresSpaces;
    private int _count;

    private PatternConverter(PatternCursor cursor, PatternGroups groups, PatternPlace place, int depth)
    {
        _cursor = cursor;
        _groups = groups;
        _place = place;
        _depth = depth;
    }

    /// <summary>
    /// Writes a pattern in the way of .NET.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="place">Where it is looked for.</param>
    /// <exception cref="FormatException">It isn't a pattern.</exception>
    /// <exception cref="NotSupportedException">It uses what .NET can't do.</exception>
    public static string Convert(string pattern, PatternPlace place)
    {
        var converter = new PatternConverter(new PatternCursor(pattern), new PatternGroups(pattern), place, 0);

        return converter.ReadAll();
    }

    private string ReadAll()
    {
        var all = new StringBuilder();
        while (!_cursor.IsAtEnd)
        {
            all.Append(ReadChoices());
            if (_cursor.TryTake(")"))
            {
                all.Append("\\)");
            }
        }

        return all.ToString();
    }

    private string ReadChoices()
    {
        var spaces = _ignoresSpaces;
        var choices = new StringBuilder();
        var start = 0;
        while (!_cursor.IsAtEnd && _cursor.Current != ')')
        {
            if (_cursor.TryTake("|"))
            {
                choices.Append('|');
                start = choices.Length;
                continue;
            }

            var next = ReadRepeated();
            if (next == Kept)
            {
                // What is before "\K" has to be there without being a part of what is found.
                choices.Insert(start, "(?<=").Append(')');
            }
            else
            {
                choices.Append(next);
            }
        }

        _ignoresSpaces = spaces;

        return choices.Length > LongestPattern ? throw new NotSupportedException("The pattern refers to itself too often.") : choices.ToString();
    }

    private string ReadRepeated()
    {
        var atom = ReadAtom();
        while (atom.Length > 0 && atom != Kept && ReadQuantifier() is { } quantifier)
        {
            atom = quantifier switch
            {
                [_, .., GivesNothingBack] => $"(?>{atom}{quantifier[..^1]})",
                _                         => atom + quantifier
            };

            SkipSpaces();
            if (_cursor.Current is '*' or '+' or '?')
            {
                atom = $"(?:{atom})";
            }
        }

        return atom;
    }

    private string? ReadQuantifier()
    {
        SkipSpaces();
        if (_cursor.Current is '*' or '+' or '?')
        {
            var sign = _cursor.Take();

            return _cursor.Current is '?' or '+' ? $"{sign}{_cursor.Take()}" : sign.ToString();
        }

        var back = _cursor.At;
        if (!_cursor.TryTake("{"))
        {
            return null;
        }

        var least = TakeDigits();
        var hasMost = _cursor.TryTake(",");
        var most = TakeDigits();
        if (!_cursor.TryTake("}") || least.Length + most.Length == 0)
        {
            _cursor.At = back;

            return null;
        }

        // "{2,0}" means "{0,2}" that gives nothing back.
        if (least.Length > 0 && most.Length > 0 && int.Parse(least, CultureInfo.InvariantCulture) > int.Parse(most, CultureInfo.InvariantCulture))
        {
            return $"{{{most},{least}}}{GivesNothingBack}";
        }

        var amount = hasMost ? $"{{{(least.Length == 0 ? "0" : least)},{most}}}" : $"{{{least}}}";

        return _cursor.TryTake("?") ? amount + "?" : amount;
    }

    private string TakeDigits()
    {
        var start = _cursor.At;
        while (char.IsAsciiDigit(_cursor.Current))
        {
            _cursor.At++;
        }

        return _cursor.Text[start.._cursor.At];
    }

    private string ReadAtom()
    {
        SkipSpaces();
        if (_cursor.IsAtEnd || _cursor.Current is ')' or '|')
        {
            return "";
        }

        var character = _cursor.Take();

        return character switch
        {
            '\\'                                                                           => ReadEscape(),
            '['                                                                            => new CharacterClassReader(_cursor).Read().Write(),
            '('                                                                            => ReadGroup(),
            '.' or '^' or '$'                                                              => character.ToString(),
            _ when char.IsHighSurrogate(character) && char.IsLowSurrogate(_cursor.Current) => $"(?:{CharacterSets.Write(character)}{CharacterSets.Write(_cursor.Take())})",
            _                                                                              => CharacterSets.Write(character)
        };
    }

    private void SkipSpaces()
    {
        while (_ignoresSpaces && !_cursor.IsAtEnd)
        {
            if (_cursor.Current == '#')
            {
                var end = _cursor.Text.IndexOf('\n', _cursor.At);
                _cursor.At = end < 0 ? _cursor.Text.Length : end;
            }
            else if (char.IsWhiteSpace(_cursor.Current))
            {
                _cursor.At++;
            }
            else
            {
                return;
            }
        }
    }

    private string ReadGroup()
    {
        if (PatternGroups.ReadName(_cursor) is not null || _cursor.Current != '?')
        {
            _count++;
            var start = _depth > 0 ? "(?:" : _groups.HasNames ? $"(?<{_count.ToString(CultureInfo.InvariantCulture)}>" : "(";

            return start + ReadInner();
        }

        if (_cursor.TryTake("?#"))
        {
            _cursor.TakeUntil(')');

            return "";
        }

        foreach (var start in (string[])["?:", "?=", "?!", "?>", "?<=", "?<!"])
        {
            if (_cursor.TryTake(start))
            {
                return $"({start}{ReadInner()}";
            }
        }

        // "(?~a)" is everything up to an "a".
        if (_cursor.TryTake("?~"))
        {
            return $"(?:(?!{ReadInner()}[\\s\\S])*";
        }

        if (_cursor.TryTake("?("))
        {
            return ReadCondition();
        }

        _cursor.Take();

        return ReadOptions();
    }

    // "(?(1)a|b)" or "(?(<name>)a|b)": one of two patterns, depending on whether a group has found anything.
    private string ReadCondition()
    {
        var group = _groups.Find(_cursor.TakeUntil(')').Trim('<', '>', '\''));
        var number = group?.Number.ToString(CultureInfo.InvariantCulture) ?? throw new NotSupportedException("A condition without a group isn't supported.");

        return $"(?({number}){ReadInner()}";
    }

    private string ReadInner()
    {
        var inner = ReadChoices();
        if (!_cursor.TryTake(")"))
        {
            throw new FormatException($"A parenthesis is missing in {_cursor.Text}");
        }

        return inner + ")";
    }

    // "(?im-x:" or "(?im-x)". What "m" means here is "s" for .NET, and spaces are left out while reading.
    private string ReadOptions()
    {
        var spaces = _ignoresSpaces;
        var options = new StringBuilder();
        var isOn = true;
        while (_cursor.Current is not (':' or ')'))
        {
            var option = _cursor.Take();
            switch (option)
            {
                case '-':
                    isOn = false;
                    options.Append('-');
                    break;
                case 'x':
                    _ignoresSpaces = isOn;
                    break;
                case 'i':
                    options.Append('i');
                    break;
                case 'm' or 's':
                    options.Append('s');
                    break;
                default:
                    throw new NotSupportedException($"(?{option} isn't supported.");
            }
        }

        var written = options.ToString().TrimEnd('-');
        if (_cursor.Take() == ')')
        {
            return written.Length == 0 ? "" : $"(?{written})";
        }

        var inner = ReadInner();
        _ignoresSpaces = spaces;

        return $"(?{written}:{inner}";
    }

    private string ReadEscape()
    {
        var escaped = _cursor.Take();

        return escaped switch
        {
            'b' or 'B' or 'd' or 'D' or 'w' or 'W' or 's' or 'S' or 'Z'      => $"\\{escaped}",
            'A'                                                              => _place.IsFirstLine ? "^" : Never,
            'G'                                                              => _place.IsAnchored ? "\\G" : Never,
            'z'                                                              => Never,
            'h'                                                              => $"[{CharacterSets.HexDigits}]",
            'H'                                                              => $"[^{CharacterSets.HexDigits}]",
            'N'                                                              => "[^\\n]",
            'O'                                                              => "[\\s\\S]",
            'R'                                                              => "(?>\\r\\n|[\\n-\\r\\u0085\\u2028\\u2029])",
            'X'                                                              => "(?>\\P{M}\\p{M}*)",
            'K'                                                              => Kept,
            'x' when PatternEscapes.ReadList(_cursor) is { Length: > 0 } all => $"(?:{string.Concat(all.Select(WriteCharacter))})",
            'p' or 'P' when _cursor.TryTake("{")                             => ReadProperty(escaped == 'P'),
            'k'                                                              => Refer(ReadReference()),
            'g'                                                              => Call(ReadReference()),
            >= '1' and <= '9'                                                => Refer(escaped + TakeDigits()),
            _                                                                => WriteCharacter(PatternEscapes.ReadCharacter(_cursor, escaped))
        };
    }

    private string ReadProperty(bool isOpposite)
    {
        var name = _cursor.TakeUntil('}');

        return $"[{(isOpposite != name.StartsWith('^') ? "^" : "")}{CharacterSets.Find(name.TrimStart('^'))}]";
    }

    private string ReadReference() => _cursor.Take() == '\'' ? _cursor.TakeUntil('\'') : _cursor.TakeUntil('>');

    private string Refer(string reference) => _groups.Find(reference) is { } group && _depth == 0 ? $"(?:\\{group.Number.ToString(CultureInfo.InvariantCulture)})" : Never;

    // "\g<name>" means the group's own pattern again, even within itself. .NET can't do that, so that it is written out a few times.
    private string Call(string reference)
    {
        if (_depth >= DeepestCall || _groups.Find(reference) is not { } group)
        {
            return Never;
        }

        var inner = new PatternCursor(group.Text);
        var converter = new PatternConverter(inner, _groups, _place, _depth + 1) { _ignoresSpaces = _ignoresSpaces };

        return $"(?:{converter.ReadAll()})";
    }

    private static string WriteCharacter(int character)
    {
        if (character <= char.MaxValue)
        {
            return CharacterSets.Write((char)character);
        }

        var halves = char.ConvertFromUtf32(character);

        return $"(?:{CharacterSets.Write(halves[0])}{CharacterSets.Write(halves[1])})";
    }
}
