using System.Globalization;

namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// Reads what stands between brackets in a pattern.
/// </summary>
/// <param name="cursor">The place in the pattern, after the opening bracket.</param>
internal sealed class CharacterClassReader(PatternCursor cursor)
{
    /// <summary>
    /// Reads to the closing bracket.
    /// </summary>
    public CharacterClass Read()
    {
        var read = new CharacterClass { IsNegated = cursor.TryTake("^") };
        if (cursor.TryTake("]"))
        {
            read.Add(@"\]");
        }

        ReadItems(read);

        return read;
    }

    private void ReadItems(CharacterClass read)
    {
        while (!cursor.TryTake("]"))
        {
            if (cursor.TryTake("&&"))
            {
                var limit = new CharacterClass();
                read.Limit = limit;
                ReadItems(limit);

                return;
            }

            if (!TryReadNamed(read))
            {
                ReadRange(read);
            }
        }
    }

    // "[:alpha:]", "[:^alpha:]", or brackets within the brackets.
    private bool TryReadNamed(CharacterClass read)
    {
        if (cursor.Is("[:") && cursor.Text.IndexOf(":]", cursor.At, StringComparison.Ordinal) is var end and > 0)
        {
            var name = cursor.Text[(cursor.At + 2)..end];
            cursor.At = end + 2;
            if (name.StartsWith('^'))
            {
                read.AddPattern($"[^{CharacterSets.Find(name[1..])}]");
            }
            else
            {
                read.Add(CharacterSets.Find(name));
            }

            return true;
        }

        if (!cursor.TryTake("["))
        {
            return false;
        }

        read.Add(Read());

        return true;
    }

    private void ReadRange(CharacterClass read)
    {
        if (ReadCharacter(read) is not { } first)
        {
            return;
        }

        var back = cursor.At;
        if (!cursor.TryTake("-") || cursor.Current is ']' or '[' || ReadEnd() is not { } last)
        {
            cursor.At = back;
            AddRange(read, first, first);

            return;
        }

        AddRange(read, first, last);
    }

    // After a hyphen, a set such as \w isn't the end of a range.
    private int? ReadEnd()
    {
        var found = new CharacterClass();

        return ReadCharacter(found);
    }

    // The character's number, or null when it was a set, which has been added then.
    private int? ReadCharacter(CharacterClass read)
    {
        var character = cursor.Take();
        if (char.IsHighSurrogate(character) && char.IsLowSurrogate(cursor.Current))
        {
            return char.ConvertToUtf32(character, cursor.Take());
        }

        return character == '\\' ? ReadEscape(read) : character;
    }

    private int? ReadEscape(CharacterClass read)
    {
        var escaped = cursor.Take();
        switch (escaped)
        {
            case 'd' or 'D' or 'w' or 'W' or 's' or 'S':
                read.Add($"\\{escaped}");
                return null;
            case 'h':
                read.Add(CharacterSets.HexDigits);
                return null;
            case 'H':
                read.AddPattern($"[^{CharacterSets.HexDigits}]");
                return null;
            case 'p' or 'P' when cursor.TryTake("{"):
                AddNamed(read, cursor.TakeUntil('}'), escaped == 'P');
                return null;
            case 'x' when PatternEscapes.ReadList(cursor) is [.. var others, var last]:
                foreach (var other in others)
                {
                    AddRange(read, other, other);
                }

                return last;
            default:
                return PatternEscapes.ReadCharacter(cursor, escaped);
        }
    }

    private static void AddNamed(CharacterClass read, string name, bool isOpposite)
    {
        var set = CharacterSets.Find(name.TrimStart('^'));
        if (isOpposite != name.StartsWith('^'))
        {
            read.AddPattern($"[^{set}]");
        }
        else
        {
            read.Add(set);
        }
    }

    private static void AddRange(CharacterClass read, int first, int last)
    {
        if (first <= char.MaxValue)
        {
            var end = (char)Math.Min(last, char.MaxValue);
            read.Add(first == end ? CharacterSets.Write((char)first) : $"{CharacterSets.Write((char)first)}-{CharacterSets.Write(end)}");
        }

        if (last > char.MaxValue)
        {
            // .NET sees two halves. The first one alone says precisely enough which characters are meant.
            var start = char.ConvertFromUtf32(Math.Max(first, 0x10000));
            var end = char.ConvertFromUtf32(last);
            read.AddPattern(first == last
                ? string.Create(CultureInfo.InvariantCulture, $"{CharacterSets.Write(start[0])}{CharacterSets.Write(start[1])}")
                : $"[{CharacterSets.Write(start[0])}-{CharacterSets.Write(end[0])}][\\uDC00-\\uDFFF]");
        }
    }
}
