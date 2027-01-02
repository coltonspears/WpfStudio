using System.Globalization;

namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// The characters that patterns write with a backslash.
/// </summary>
internal static class PatternEscapes
{
    /// <summary>
    /// Reads which character an escape stands for.
    /// </summary>
    /// <param name="cursor">The place after the letter.</param>
    /// <param name="escaped">The letter after the backslash.</param>
    /// <returns>The character's number.</returns>
    public static int ReadCharacter(PatternCursor cursor, char escaped) => escaped switch
    {
        'a' => '\a',
        'b' => '\b',
        'e' => '\u001B',
        'f' => '\f',
        'n' => '\n',
        'r' => '\r',
        't' => '\t',
        'v' => '\v',
        'x' => ReadHex(cursor, 2),
        'u' => ReadHex(cursor, 4),
        '0' => ReadOctal(cursor),
        _   => escaped
    };

    /// <summary>
    /// Reads "{41 42}" after "\x", which stands for one or more characters.
    /// </summary>
    /// <param name="cursor">The place after the letter.</param>
    /// <returns>The characters' numbers. Empty when there is no brace.</returns>
    public static int[] ReadList(PatternCursor cursor) => cursor.TryTake("{")
        ?
        [
            .. cursor
                .TakeUntil('}')
                .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(number => int.Parse(number, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
        ]
        : [];

    private static int ReadHex(PatternCursor cursor, int digits)
    {
        var start = cursor.At;
        while (cursor.At - start < digits && char.IsAsciiHexDigit(cursor.Current))
        {
            cursor.At++;
        }

        return cursor.At == start ? 0 : int.Parse(cursor.Text.AsSpan(start, cursor.At - start), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    private static int ReadOctal(PatternCursor cursor)
    {
        var value = 0;
        for (var digit = 0; digit < 2 && cursor.Current is >= '0' and <= '7'; digit++)
        {
            value = (value * 8) + (cursor.Take() - '0');
        }

        return value;
    }
}
