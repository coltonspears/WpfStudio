namespace WpfStudio.Extensions.Grammars.Patterns;

/// <summary>
/// The sets of characters that grammars name, in .NET's words for the inside of brackets.
/// </summary>
internal static class CharacterSets
{
    /// <summary>
    /// The digits of hexadecimal numbers.
    /// </summary>
    public const string HexDigits = "0-9a-fA-F";

    private const string Plain = "_\"',/:;<=>@`~!%";
    private const string Visible = @"\p{L}\p{M}\p{N}\p{P}\p{S}";

    private static readonly Dictionary<string, string> s_sets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["alnum"] = @"\p{L}\p{M}\p{Nd}",
        ["alpha"] = @"\p{L}\p{M}",
        ["alphabetic"] = @"\p{L}\p{M}",
        ["ascii"] = @"\x00-\x7F",
        ["blank"] = @"\t\p{Zs}",
        ["cntrl"] = @"\p{Cc}",
        ["digit"] = @"\p{Nd}",
        ["graph"] = Visible,
        ["lower"] = @"\p{Ll}",
        ["lowercase"] = @"\p{Ll}",
        ["print"] = Visible + @"\p{Zs}",
        ["punct"] = @"\p{P}\p{S}",
        ["space"] = @"\s",
        ["upper"] = @"\p{Lu}",
        ["uppercase"] = @"\p{Lu}",
        ["word"] = @"\w",
        ["xdigit"] = HexDigits,
        ["any"] = @"\s\S",
        ["letter"] = @"\p{L}",
        ["mark"] = @"\p{M}",
        ["number"] = @"\p{N}",
        ["punctuation"] = @"\p{P}",
        ["symbol"] = @"\p{S}",
        ["separator"] = @"\p{Z}",

        // .NET sees characters such as emoji as two of them, where others see none, so that this stands for one that is in no text.
        ["surrogate"] = @"\uFFFF",
        ["latin"] = @"a-zA-Z\u00AA\u00BA\u00C0-\u00D6\u00D8-\u00F6\u00F8-\u02B8\u1E00-\u1EFF",
        ["greek"] = @"\p{IsGreek}\p{IsGreekExtended}",
        ["cyrillic"] = @"\p{IsCyrillic}",
        ["hebrew"] = @"\p{IsHebrew}",
        ["arabic"] = @"\p{IsArabic}",
        ["han"] = @"\u2E80-\u2FD5\u3005\u3007\u3021-\u3029\u3400-\u4DBF\u4E00-\u9FFF\uF900-\uFAFF",
        ["hiragana"] = @"\p{IsHiragana}",
        ["katakana"] = @"\p{IsKatakana}",
        ["hangul"] = @"\p{IsHangulJamo}\p{IsHangulSyllables}"
    };

    /// <summary>
    /// Finds the characters of a set. A name that isn't known here is taken as one that .NET knows, such as "Lu".
    /// </summary>
    /// <param name="name">The set's name.</param>
    public static string Find(string name)
    {
        var plain = name.Replace("_", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);

        return s_sets.GetValueOrDefault(plain) ?? $$"""\p{{{plain}}}""";
    }

    /// <summary>
    /// Writes one character in a way that means the same everywhere in a pattern.
    /// </summary>
    /// <param name="character">The character.</param>
    public static string Write(char character) =>
        char.IsAsciiLetterOrDigit(character) || Plain.Contains(character, StringComparison.Ordinal) ? character.ToString() : $"\\u{(int)character:X4}";
}
