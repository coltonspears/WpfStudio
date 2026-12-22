using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.EditorConfig;

/// <summary>
/// A section name of an <c>.editorconfig</c> file, matched against a file's path relative to that file's folder, as the
/// EditorConfig specification describes: <c>*</c> stays within one folder, <c>**</c> crosses folders, <c>?</c> is one
/// character, <c>[abc]</c> and <c>[!abc]</c> are sets, <c>{a,b}</c> are alternatives (nested too) and <c>{1..9}</c> is a
/// whole-number range. A name without a slash matches the file name in any folder below; one with a slash is anchored at
/// the folder of the <c>.editorconfig</c>.
/// </summary>
public sealed class EditorConfigGlob
{
    private readonly Regex _regex;
    private readonly (long Low, long High)[] _ranges;

    private EditorConfigGlob(string pattern, Regex regex, (long, long)[] ranges)
    {
        Pattern = pattern;
        _regex = regex;
        _ranges = ranges;
    }

    public string Pattern { get; }

    /// <param name="ignoreCase">Windows file names are compared without regard to case; the specification itself is case-sensitive.</param>
    public static EditorConfigGlob Parse(string section, bool ignoreCase)
    {
        var glob = section;
        // A name with a slash is a path from the .editorconfig's folder; one without matches a file name at any depth.
        glob = glob.Contains('/', StringComparison.Ordinal) ? (glob.StartsWith('/') ? glob : "/" + glob) : "**/" + glob;
        var ranges = new List<(long, long)>();
        var body = Translate(glob, ranges);
        var options = RegexOptions.CultureInvariant | RegexOptions.Singleline | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        return new(section, new Regex("^" + body + "$", options, TimeSpan.FromMilliseconds(250)), [.. ranges]);
    }

    /// <summary>True when <paramref name="relativePath"/>, with forward slashes and no leading slash, is in this section.</summary>
    public bool IsMatch(string relativePath)
    {
        Match match;
        try
        {
            match = _regex.Match("/" + relativePath);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
        if (!match.Success) return false;
        for (var i = 0; i < _ranges.Length; i++)
        {
            if (match.Groups[i + 1] is not { Success: true } group) continue; // A range in an alternative that was not taken.
            var text = group.Value;
            if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)) return false;
            // A leading zero is not a number in the range: {1..10} does not match "01".
            var digits = text.TrimStart('+', '-');
            if (digits.Length > 1 && digits[0] == '0') return false;
            if (value < _ranges[i].Low || value > _ranges[i].High) return false;
        }
        return true;
    }

    private static readonly Regex NumericRange = new(@"^([+-]?\d+)\.\.([+-]?\d+)$", RegexOptions.CultureInvariant);

    // The translation follows the reference implementations (editorconfig-core-py and -js), so their test cases hold here too.
    private static string Translate(string pattern, List<(long, long)> ranges)
    {
        var result = new StringBuilder(pattern.Length * 2);
        var matchingBraces = BracesBalance(pattern);
        int index = 0, length = pattern.Length, braceLevel = 0;
        bool inBrackets = false;
        while (index < length)
        {
            var current = pattern[index++];
            switch (current)
            {
                case '*':
                    if (index < length && pattern[index] == '*')
                    {
                        index++;
                        // "/**/" also matches a single slash: a/**/b matches a/b.
                        if (result.Length > 0 && result[^1] == '/' && index < length && pattern[index] == '/')
                        {
                            result.Length--;
                            result.Append("(?:/|/.*/)");
                            index++;
                        }
                        else result.Append(".*");
                    }
                    else result.Append("[^/]*");
                    break;
                case '?':
                    result.Append("[^/]");
                    break;
                case '[':
                    if (inBrackets)
                    {
                        result.Append("\\[");
                        break;
                    }
                    var close = index;
                    var hasSlash = false;
                    while (close < length && pattern[close] != ']')
                    {
                        if (pattern[close] == '/' && pattern[close - 1] != '\\')
                        {
                            hasSlash = true;
                            break;
                        }
                        close++;
                    }
                    if (close >= length && !hasSlash)
                    {
                        result.Append("\\[");
                        break;
                    } // No closing bracket: a literal.
                    if (hasSlash)
                    {
                        // A set cannot hold a slash; the brackets are literal text then.
                        var end = pattern.IndexOf(']', close);
                        var literalEnd = end < 0 ? length : end + 1;
                        result.Append(Regex.Escape(pattern[(index - 1)..literalEnd]));
                        index = literalEnd;
                        break;
                    }
                    if (index < length && pattern[index] is '!' or '^')
                    {
                        index++;
                        result.Append("[^/");
                    } // A negated set never matches a slash.
                    else result.Append('[');
                    inBrackets = true;
                    break;
                case ']':
                    result.Append(inBrackets ? "]" : "\\]");
                    inBrackets = false;
                    break;
                case '-':
                    result.Append(inBrackets ? "-" : "\\-");
                    break;
                case '\\':
                    if (index < length) result.Append(Regex.Escape(pattern[index++].ToString()));
                    else result.Append("\\\\");
                    break;
                case '{':
                    if (inBrackets)
                    {
                        result.Append("\\{");
                        break;
                    }
                    var closing = FindClosingBrace(pattern, index, out var hasComma);
                    if (closing >= 0 && !hasComma)
                    {
                        var inner = pattern[index..closing];
                        if (NumericRange.Match(inner) is { Success: true } range
                            && long.TryParse(range.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var low)
                            && long.TryParse(range.Groups[2].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var high))
                        {
                            ranges.Add((Math.Min(low, high), Math.Max(low, high)));
                            result.Append(@"([+-]?\d+)");
                        }
                        else result.Append("\\{").Append(Translate(inner, ranges)).Append("\\}"); // {single} is the literal text.
                        index = closing + 1;
                    }
                    else if (matchingBraces)
                    {
                        result.Append("(?:");
                        braceLevel++;
                    }
                    else result.Append("\\{");
                    break;
                case ',':
                    result.Append(braceLevel > 0 && !inBrackets ? "|" : "\\,");
                    break;
                case '}':
                    if (braceLevel > 0 && !inBrackets)
                    {
                        result.Append(')');
                        braceLevel--;
                    }
                    else result.Append("\\}");
                    break;
                case '/':
                    result.Append('/');
                    break;
                default:
                    result.Append(inBrackets && current == '^' ? "\\^" : Regex.Escape(current.ToString()));
                    break;
            }
        }
        // An unclosed set is literal text; a translation that leaves one open would not compile.
        if (inBrackets) return Regex.Escape(pattern);
        return result.ToString();
    }

    // The closing brace of the group opened just before start, and whether the group has a comma at its own level.
    private static int FindClosingBrace(string pattern, int start, out bool hasComma)
    {
        hasComma = false;
        var depth = 0;
        for (var i = start; i < pattern.Length; i++)
        {
            switch (pattern[i])
            {
                case '\\':
                    i++;
                    break;
                case '{':
                    depth++;
                    break;
                case ',' when depth == 0:
                    hasComma = true;
                    break;
                case '}' when depth == 0:
                    return i;
                case '}':
                    depth--;
                    break;
            }
        }
        return -1;
    }

    // With an unmatched brace anywhere, every brace is literal text.
    private static bool BracesBalance(string pattern)
    {
        var depth = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '\\')
            {
                i++;
                continue;
            }
            if (pattern[i] == '{') depth++;
            else if (pattern[i] == '}' && --depth < 0) return false;
        }
        return depth == 0;
    }
}
