using System.Globalization;
using System.Text.Json.Nodes;
using WpfStudio.Extensions.Grammars.Patterns;
using WpfStudio.Extensions.Grammars.Rules;

namespace WpfStudio.Extensions.Grammars.Reading;

/// <summary>
/// Reads grammars in TextMate's format.
/// </summary>
internal static class GrammarReader
{
    /// <summary>
    /// Reads a grammar.
    /// </summary>
    /// <param name="file">What the grammar's file has in it.</param>
    /// <returns>Null when it isn't a grammar.</returns>
    public static Grammar? Read(JsonObject file)
    {
        if (TextOf(file, "scopeName") is not { } scope || file["patterns"] is not JsonArray)
        {
            return null;
        }

        var grammar = new Grammar(scope)
        {
            Name = TextOf(file, "name") ?? scope,
            FileTypes = [.. ListOf(file, "fileTypes").Select(type => type.ToString().TrimStart('.'))]
        };
        AddRules(file, grammar.Repository);
        grammar.Root = new GroupRule
        {
            Name = scope,
            Parts = ReadParts(file, grammar.Repository)
        };

        return grammar;
    }

    private static void AddRules(JsonObject rule, Repository repository)
    {
        if (rule["repository"] is not JsonObject rules)
        {
            return;
        }

        foreach (var named in rules)
        {
            if (named.Value is JsonObject value)
            {
                repository.Add(named.Key, ReadRule(value, repository));
            }
        }
    }

    private static IReadOnlyList<GrammarRule> ReadParts(JsonObject rule, Repository repository) =>
        [
            .. ListOf(rule, "patterns")
                .OfType<JsonObject>()
                .Where(part => !IsOff(part))
                .Select(part => ReadRule(part, repository))
        ];

    private static GrammarRule ReadRule(JsonObject rule, Repository outer)
    {
        var repository = outer;
        if (rule["repository"] is JsonObject)
        {
            repository = new Repository(outer.Grammar, outer);
            AddRules(rule, repository);
        }

        if (TextOf(rule, "match") is { } match)
        {
            return new MatchRule(new Pattern(match))
            {
                Name = TextOf(rule, "name"),
                Captures = ReadCaptures(rule, repository, "captures")
            };
        }

        if (TextOf(rule, "begin") is { } begin)
        {
            return ReadBlock(rule, repository, begin);
        }

        return TextOf(rule, "include") is { } target ? new IncludeRule(target, repository) : ReadGroup(rule, repository);
    }

    private static BlockRule ReadBlock(JsonObject rule, Repository repository, string begin)
    {
        var goesOn = TextOf(rule, "while");

        return new BlockRule(new Pattern(begin), new Pattern(goesOn ?? TextOf(rule, "end") ?? "(?!)"))
        {
            Name = TextOf(rule, "name"),
            ContentName = TextOf(rule, "contentName"),
            IsWhile = goesOn is not null,
            IsEndLast = TextOf(rule, "applyEndPatternLast") is "1" or "true",
            BeginCaptures = ReadCaptures(rule, repository, "beginCaptures", "captures"),
            EndCaptures = ReadCaptures(rule, repository, goesOn is null ? "endCaptures" : "whileCaptures", "captures"),
            Parts = ReadParts(rule, repository)
        };
    }

    private static GroupRule ReadGroup(JsonObject rule, Repository repository) => new()
    {
        Name = TextOf(rule, "name"),
        Parts = ReadParts(rule, repository)
    };

    // The groups are an object with their numbers as names. Some grammars have a list instead.
    private static Captures ReadCaptures(JsonObject rule, Repository repository, params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            if (rule[name] is { } found)
            {
                // "1" and "01" are the same number.
                var groups = Numbered(found)
                    .DistinctBy(group => group.Key)
                    .ToDictionary(group => group.Key, group => ReadGroup(group.Value, repository));

                return groups.Count == 0 ? Captures.None : new Captures(groups);
            }
        }

        return Captures.None;
    }

    private static IEnumerable<KeyValuePair<int, JsonObject>> Numbered(JsonNode groups)
    {
        if (groups is JsonArray list)
        {
            for (var number = 0; number < list.Count; number++)
            {
                if (list[number] is JsonObject group)
                {
                    yield return KeyValuePair.Create(number, group);
                }
            }
        }

        if (groups is JsonObject named)
        {
            foreach (var (name, value) in named)
            {
                if (value is JsonObject group && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    yield return KeyValuePair.Create(number, group);
                }
            }
        }
    }

    private static bool IsOff(JsonObject rule) => TextOf(rule, "disabled") is "1" or "true";

    private static IEnumerable<JsonNode> ListOf(JsonObject rule, string name) => (rule[name] as JsonArray)?.OfType<JsonNode>() ?? [];

    private static string? TextOf(JsonObject rule, string name) => (rule[name] as JsonValue)?.ToString();
}
