using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WpfStudio.Extensions.Grammars.Typing;

/// <summary>
/// Reads the files named "language-configuration.json".
/// </summary>
internal static class LanguageRulesReader
{
    private static readonly TimeSpan s_longest = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Reads the rules.
    /// </summary>
    /// <param name="file">What the file has in it.</param>
    public static LanguageRules Read(JsonObject file)
    {
        var comments = file["comments"] as JsonObject;
        var indents = file["indentationRules"] as JsonObject;
        var rules = new LanguageRules
        {
            LineComment = ReadLineComment(comments?["lineComment"]),
            BlockComment = ReadPair(comments?["blockComment"]),
            Brackets = ReadPairs(file["brackets"]),
            ClosingPairs = [.. ReadPairs(file["autoClosingPairs"]).OrderByDescending(pair => pair.Open.Length)],
            SurroundingPairs = ReadPairs(file["surroundingPairs"] ?? file["autoClosingPairs"]),
            IncreaseIndent = ReadPattern(indents?["increaseIndentPattern"]),
            DecreaseIndent = ReadPattern(indents?["decreaseIndentPattern"]),
            IndentNextLine = ReadPattern(indents?["indentNextLinePattern"]),
            EnterRules = [.. Items(file["onEnterRules"]).OfType<JsonObject>().Select(ReadEnterRule).OfType<EnterRule>()]
        };

        return TextOf(file["autoCloseBefore"]) is { } closeBefore ? rules with { CloseBefore = closeBefore } : rules;
    }

    // Newer files have an object with the text in it.
    private static string? ReadLineComment(JsonNode? comment) => TextOf(comment is JsonObject found ? found["comment"] : comment);

    private static IReadOnlyList<TextPair> ReadPairs(JsonNode? pairs) => [.. Items(pairs).Select(ReadPair).OfType<TextPair>()];

    // Either a list of two texts or an object.
    private static TextPair? ReadPair(JsonNode? pair)
    {
        var (open, close) = pair switch
        {
            JsonArray { Count: >= 2 } both => (TextOf(both[0]), TextOf(both[1])),
            JsonObject named               => (TextOf(named["open"]), TextOf(named["close"])),
            _                              => (null, null)
        };

        return open is not { Length: > 0 } || close is not { Length: > 0 }
            ? null
            : new TextPair(open, close)
            {
                NotIn = pair is JsonObject all ? [.. Items(all["notIn"]).Select(TextOf).OfType<string>()] : []
            };
    }

    private static EnterRule? ReadEnterRule(JsonObject rule)
    {
        if (ReadPattern(rule["beforeText"]) is not { } before || rule["action"] is not JsonObject action)
        {
            return null;
        }

        var indent = TextOf(action["indent"]) switch
        {
            "indent"        => EnterIndent.Indent,
            "outdent"       => EnterIndent.Outdent,
            "indentOutdent" => EnterIndent.IndentOutdent,
            _               => EnterIndent.None
        };

        return new EnterRule(before, indent)
        {
            After = ReadPattern(rule["afterText"]),
            Previous = ReadPattern(rule["previousLineText"]),
            Append = TextOf(action["appendText"]) ?? "",
            Remove = action["removeText"] is JsonValue remove && remove.TryGetValue(out int count) ? count : 0
        };
    }

    // Either the pattern itself or an object with it and its flags, as in JavaScript.
    private static Regex? ReadPattern(JsonNode? pattern)
    {
        var text = TextOf(pattern is JsonObject named ? named["pattern"] : pattern);
        if (text is null)
        {
            return null;
        }

        var flags = TextOf((pattern as JsonObject)?["flags"]) ?? "";
        var options = RegexOptions.CultureInvariant | (flags.Contains('i', StringComparison.Ordinal) ? RegexOptions.IgnoreCase : RegexOptions.None);
        try
        {
            return new Regex(text, options, s_longest);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static IEnumerable<JsonNode> Items(JsonNode? list) => (list as JsonArray)?.OfType<JsonNode>() ?? [];

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
}
