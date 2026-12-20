using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WpfStudio.Api.Import;

namespace WpfStudio.Api.Contract;

/// <summary>
/// Collects findings up to a cap and counts the rest, so a body with a thousand wrong items costs a thousand counts and a
/// bounded list. A branch of <c>oneOf</c> or <c>anyOf</c> is tried in a sink of its own, to tell whether it fits.
/// </summary>
internal sealed class ApiContractFindingSink(int limit)
{
    private readonly List<ApiContractFinding> _findings = [];

    public IReadOnlyList<ApiContractFinding> Findings => _findings;
    public int Count { get; private set; }
    public int Errors { get; private set; }
    public int Omitted => Count - _findings.Count;

    public void Add(ApiContractFinding finding)
    {
        Count++;
        if (finding.Severity == ApiContractSeverity.Error) Errors++;
        if (_findings.Count < limit) _findings.Add(finding);
    }

    public void Add(string path, string rule, string expected, string actual, ApiContractSeverity severity = ApiContractSeverity.Error) =>
        Add(new ApiContractFinding(path, rule, ApiContractSchemaValidator.Clip(expected), ApiContractSchemaValidator.Clip(actual), severity));

    /// <summary>Takes in what a branch found: its findings, and the count of those it did not keep.</summary>
    public void AddFrom(ApiContractFindingSink branch)
    {
        foreach (var finding in branch.Findings) Add(finding);
        Count += branch.Omitted;
    }
}

/// <summary>
/// Holds a JSON body against an OpenAPI schema, for a response: the part of JSON Schema that OpenAPI 3.0 and 3.1 descriptions use.
/// <c>type</c> (with <c>nullable</c> in 3.0 and type arrays in 3.1), <c>required</c>, <c>properties</c>, <c>additionalProperties</c>,
/// <c>items</c>, <c>enum</c>, <c>const</c>, the common <c>format</c>s, lengths with a time-limited <c>pattern</c>, bounds, item counts and
/// <c>uniqueItems</c>, and <c>allOf</c>, <c>oneOf</c> and <c>anyOf</c> with the <c>discriminator</c>'s mapping. A <c>writeOnly</c>
/// property is not required in a response and is a warning when one is returned.
/// </summary>
internal sealed partial class ApiContractSchemaValidator(ApiContractDocument document)
{
    /// <summary>How deep schemas may nest while one value is checked, references and <c>allOf</c> included, before they are taken for a loop.</summary>
    public const int MaxDepth = 64;
    /// <summary>The longest a <c>pattern</c> may take on one value.</summary>
    public static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(250);
    /// <summary>The longest expected or actual text a finding keeps.</summary>
    public const int MaxText = 4000;
    // How many findings a branch of oneOf or anyOf keeps while it is tried: enough to say why the closest one failed.
    private const int BranchLimit = 8;
    private readonly Dictionary<string, Regex?> _patterns = new(StringComparer.Ordinal);

    public void Validate(JsonElement value, ApiContractNode schema, string pointer, ApiContractFindingSink sink) => Check(value, schema, pointer, sink, 0);

    private void Check(JsonElement value, ApiContractNode schema, string pointer, ApiContractFindingSink sink, int depth)
    {
        if (depth > MaxDepth)
        {
            sink.Add(pointer, "$ref", $"schemas nested at most {MaxDepth} deep", "deeper: the schema refers to itself without end", ApiContractSeverity.Warning);
            return;
        }
        // A 3.1 schema may be true (anything) or false (nothing).
        if (schema.Node is JsonValue boolean && boolean.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
        {
            if (boolean.GetValueKind() == JsonValueKind.False) sink.Add(pointer, "false", "no value: the schema is false", Describe(value));
            return;
        }
        if (schema.Object is not { } obj) return;
        // 3.0 has no null type: nullable lets null through. Read before a $ref too, where descriptions often put it.
        if (!document.Is31 && value.ValueKind == JsonValueKind.Null && obj.Flag("nullable")) return;
        if (obj.Text("$ref") is { } reference)
        {
            var (target, problem) = document.Follow(reference, schema.File);
            if (problem is not null) sink.Add(pointer, "$ref", reference, problem, ApiContractSeverity.Warning);
            else Check(value, target, pointer, sink, depth + 1);
            // In 3.0 the keywords beside a $ref are ignored; in 3.1 they apply as well.
            if (!document.Is31 || obj.Count == 1) return;
        }
        if (!CheckType(value, obj, pointer, sink)) return;
        if (obj["enum"] is JsonArray choices && !choices.Any(choice => Same(value, choice)))
            sink.Add(pointer, "enum", "one of " + string.Join(", ", choices.Take(20).Select(choice => choice?.ToJsonString() ?? "null")) + (choices.Count > 20 ? $" ({choices.Count - 20} more)" : ""), Describe(value));
        if (obj.TryGetPropertyValue("const", out var constant) && !Same(value, constant))
            sink.Add(pointer, "const", constant?.ToJsonString() ?? "null", Describe(value));
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                CheckObject(value, obj, schema.File, pointer, sink, depth);
                break;
            case JsonValueKind.Array:
                CheckArray(value, obj, schema.File, pointer, sink, depth);
                break;
            case JsonValueKind.String:
                CheckString(value.GetString()!, obj, pointer, sink);
                break;
            case JsonValueKind.Number:
                CheckNumber(value, obj, pointer, sink);
                break;
        }
        if (obj.Array("allOf") is { } all)
            foreach (var part in all) Check(value, new ApiContractNode(part, schema.File), pointer, sink, depth + 1);
        var oneOf = obj.Array("oneOf");
        var anyOf = obj.Array("anyOf");
        if (oneOf is null && anyOf is null) return;
        if (obj.Object("discriminator") is { } discriminator && discriminator.Text("propertyName") is { Length: > 0 } property && value.ValueKind == JsonValueKind.Object)
        {
            CheckDiscriminated(value, discriminator, property, (oneOf ?? anyOf)!, schema.File, pointer, sink, depth);
            return;
        }
        if (oneOf is not null) CheckBranches(value, oneOf, exactlyOne: true, schema.File, pointer, sink, depth);
        if (anyOf is not null) CheckBranches(value, anyOf, exactlyOne: false, schema.File, pointer, sink, depth);
    }

    // ------------------------------------------------------------------ type

    /// <summary>False when the value is not of the schema's type: nothing else about it is checked then.</summary>
    private bool CheckType(JsonElement value, JsonObject schema, string pointer, ApiContractFindingSink sink)
    {
        if (!schema.TryGetPropertyValue("type", out var typeNode) || typeNode is null) return true;
        // YAML reads an unquoted null in a type list as null itself rather than the word.
        var types = typeNode is JsonArray array ? array.Select(entry => entry?.ToString() ?? "null").ToList() : [typeNode.ToString()];
        if (types.Any(type => Fits(value, type))) return true;
        var expected = string.Join(" or ", types);
        if (!document.Is31 && schema.Flag("nullable")) expected += " or null";
        sink.Add(pointer, "type", expected, KindOf(value) + (value.ValueKind == JsonValueKind.Null && !document.Is31 ? " (3.0 allows null only with nullable: true)" : ""));
        return false;
    }

    private static bool Fits(JsonElement value, string type) => type switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && IsInteger(value),
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => true,
    };

    private static bool IsInteger(JsonElement value) =>
        value.TryGetDecimal(out var number) ? number == decimal.Truncate(number) : value.TryGetDouble(out var real) && double.IsFinite(real) && real == Math.Floor(real);

    private static string KindOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        JsonValueKind.String => "string",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        JsonValueKind.Number => IsInteger(value) ? "integer" : "number",
        _ => "null",
    };

    // ------------------------------------------------------------------ objects and arrays

    private void CheckObject(JsonElement value, JsonObject schema, ApiContractFile file, string pointer, ApiContractFindingSink sink, int depth)
    {
        var properties = schema.Object("properties");
        foreach (var required in (schema.Array("required") ?? []).Select(entry => entry?.ToString()).OfType<string>())
        {
            if (value.TryGetProperty(required, out _)) continue;
            // A property only ever sent to the server is not returned, so a response need not have it.
            if (properties?[required] is { } declared && IsFlagged(new ApiContractNode(declared, file), "writeOnly")) continue;
            sink.Add(pointer + "/" + Escape(required), "required", $"property '{required}'", "missing");
        }
        var additional = schema["additionalProperties"];
        foreach (var property in value.EnumerateObject())
        {
            var at = pointer + "/" + Escape(property.Name);
            if (properties is not null && properties.TryGetPropertyValue(property.Name, out var declared) && declared is not null)
            {
                var node = new ApiContractNode(declared, file);
                if (IsFlagged(node, "writeOnly")) sink.Add(at, "writeOnly", "not returned: the property is write-only", "returned", ApiContractSeverity.Warning);
                Check(property.Value, node, at, sink, depth + 1);
            }
            else if (additional is JsonValue flag && flag.GetValueKind() == JsonValueKind.False)
                sink.Add(at, "additionalProperties", "no properties beyond those listed", $"'{property.Name}'");
            else if (additional is JsonObject)
                Check(property.Value, new ApiContractNode(additional, file), at, sink, depth + 1);
        }
    }

    /// <summary>Whether a schema, or the one its reference names, sets a flag such as <c>writeOnly</c>.</summary>
    private bool IsFlagged(ApiContractNode schema, string flag)
    {
        if (schema.Object.Flag(flag)) return true;
        var (target, problem) = document.Resolve(schema);
        return problem is null && target.Object.Flag(flag);
    }

    private void CheckArray(JsonElement value, JsonObject schema, ApiContractFile file, string pointer, ApiContractFindingSink sink, int depth)
    {
        var count = value.GetArrayLength();
        if (Number(schema["minItems"]) is { } least && count < least) sink.Add(pointer, "minItems", $"at least {least} items", $"{count}");
        if (Number(schema["maxItems"]) is { } most && count > most) sink.Add(pointer, "maxItems", $"at most {most} items", $"{count}");
        if (schema.Flag("uniqueItems"))
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                if (!seen.TryAdd(Canonical(item), index)) sink.Add($"{pointer}/{index}", "uniqueItems", "items that all differ", $"the same as item {seen[Canonical(item)]}");
                index++;
            }
        }
        if (schema["items"] is { } items and (JsonObject or JsonValue))
        {
            var index = 0;
            foreach (var item in value.EnumerateArray()) Check(item, new ApiContractNode(items, file), $"{pointer}/{index++}", sink, depth + 1);
        }
    }

    // ------------------------------------------------------------------ strings and numbers

    private void CheckString(string text, JsonObject schema, string pointer, ApiContractFindingSink sink)
    {
        var length = -1;
        int Length() => length >= 0 ? length : length = text.EnumerateRunes().Count();
        if (Number(schema["minLength"]) is { } least && Length() < least) sink.Add(pointer, "minLength", $"at least {least} characters", $"{Length()}");
        if (Number(schema["maxLength"]) is { } most && Length() > most) sink.Add(pointer, "maxLength", $"at most {most} characters", $"{Length()}");
        if (schema.Text("pattern") is { Length: > 0 } pattern)
        {
            var regex = Pattern(pattern, pointer, sink);
            if (regex is not null)
            {
                try
                {
                    if (!regex.IsMatch(text)) sink.Add(pointer, "pattern", pattern, Quote(text));
                }
                catch (RegexMatchTimeoutException)
                {
                    sink.Add(pointer, "pattern", pattern, $"not checked: the pattern took longer than {PatternTimeout.TotalMilliseconds:0} ms", ApiContractSeverity.Warning);
                }
            }
        }
        if (schema.Text("format") is { } format && !FormatFits(format, text)) sink.Add(pointer, "format", format, Quote(text));
    }

    private Regex? Pattern(string pattern, string pointer, ApiContractFindingSink sink)
    {
        if (_patterns.TryGetValue(pattern, out var known)) return known;
        Regex? regex = null;
        try
        {
            regex = new Regex(pattern, RegexOptions.CultureInvariant, PatternTimeout);
        }
        catch (ArgumentException exception)
        {
            sink.Add(pointer, "pattern", pattern, "not checked: the pattern could not be read: " + exception.Message, ApiContractSeverity.Warning);
        }
        return _patterns[pattern] = regex;
    }

    private static bool FormatFits(string format, string text) => format switch
    {
        "date-time" => DateTimeText().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _),
        "date" => DateText().IsMatch(text) && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
        "uuid" => Guid.TryParseExact(text, "D", out _),
        "email" => EmailText().IsMatch(text),
        "uri" => UriText().IsMatch(text) && Uri.TryCreate(text, UriKind.Absolute, out _),
        _ => true,
    };

    private static void CheckNumber(JsonElement value, JsonObject schema, string pointer, ApiContractFindingSink sink)
    {
        var raw = value.GetRawText();
        var number = Parse(raw) ?? 0;
        if (Number(schema["minimum"]) is { } minimum)
        {
            var exclusive = schema["exclusiveMinimum"] is JsonValue flag && flag.GetValueKind() == JsonValueKind.True;
            if (exclusive ? number <= minimum : number < minimum) sink.Add(pointer, exclusive ? "exclusiveMinimum" : "minimum", (exclusive ? "more than " : "at least ") + Show(minimum), raw);
        }
        if (Number(schema["maximum"]) is { } maximum)
        {
            var exclusive = schema["exclusiveMaximum"] is JsonValue flag && flag.GetValueKind() == JsonValueKind.True;
            if (exclusive ? number >= maximum : number > maximum) sink.Add(pointer, exclusive ? "exclusiveMaximum" : "maximum", (exclusive ? "less than " : "at most ") + Show(maximum), raw);
        }
        // 3.1 gives the exclusive bounds as numbers of their own.
        if (Number(schema["exclusiveMinimum"]) is { } above && number <= above) sink.Add(pointer, "exclusiveMinimum", "more than " + Show(above), raw);
        if (Number(schema["exclusiveMaximum"]) is { } below && number >= below) sink.Add(pointer, "exclusiveMaximum", "less than " + Show(below), raw);
        var fits = schema.Text("format") switch
        {
            "int32" => value.TryGetInt32(out _) || IsInteger(value) && number is >= int.MinValue and <= int.MaxValue,
            "int64" => value.TryGetInt64(out _) || IsInteger(value) && number is >= long.MinValue and <= long.MaxValue,
            "float" => value.TryGetDouble(out var single) && double.IsFinite(single) && Math.Abs(single) <= float.MaxValue,
            "double" => value.TryGetDouble(out var real) && double.IsFinite(real),
            _ => true,
        };
        if (!fits) sink.Add(pointer, "format", schema.Text("format")!, raw);
    }

    /// <summary>A number in a schema, such as a bound: null when there is none, or it is a flag rather than a number.</summary>
    private static decimal? Number(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number ? Parse(value.ToJsonString()) : null;

    // Past what a decimal holds, a number is compared as the largest one it does hold: (double)decimal.MaxValue would round up past it.
    private const double Largest = 7.9e28;

    private static decimal? Parse(string raw) =>
        decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var exact) ? exact
        : double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) && double.IsFinite(real) ? (decimal)Math.Clamp(real, -Largest, Largest) : null;

    private static string Show(decimal number) => number.ToString("G29", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ allOf, oneOf, anyOf

    private void CheckBranches(JsonElement value, JsonArray branches, bool exactlyOne, ApiContractFile file, string pointer, ApiContractFindingSink sink, int depth)
    {
        ApiContractFindingSink? fitting = null, closest = null;
        var fits = 0;
        foreach (var branch in branches)
        {
            var trial = new ApiContractFindingSink(BranchLimit);
            Check(value, new ApiContractNode(branch, file), pointer, trial, depth + 1);
            if (trial.Errors == 0)
            {
                fits++;
                fitting ??= trial;
            }
            else if (closest is null || trial.Errors < closest.Errors) closest = trial;
        }
        var rule = exactlyOne ? "oneOf" : "anyOf";
        if (fits == 0)
        {
            var why = closest?.Findings.FirstOrDefault(finding => finding.Severity == ApiContractSeverity.Error) is { } first ? $"; the closest fails {first.Rule} at {first.Where}: expected {first.Expected}, got {first.Actual}" : "";
            sink.Add(pointer, rule, exactlyOne ? $"exactly one of {branches.Count} schemas" : $"at least one of {branches.Count} schemas", "none fits" + why);
        }
        else if (exactlyOne && fits > 1) sink.Add(pointer, rule, $"exactly one of {branches.Count} schemas", $"{fits} fit; add a discriminator, or make the schemas exclude each other");
        else sink.AddFrom(fitting!);
    }

    /// <summary>
    /// The discriminator picks one schema by a property's value: through its mapping, or by the name of a schema the branches refer to.
    /// Only that schema is held against the value.
    /// </summary>
    private void CheckDiscriminated(JsonElement value, JsonObject discriminator, string property, JsonArray branches, ApiContractFile file, string pointer, ApiContractFindingSink sink, int depth)
    {
        var mapping = discriminator.Object("mapping");
        var names = branches.Select(branch => branch.Text("$ref")).OfType<string>().ToList();
        var known = (mapping?.Select(entry => entry.Key) ?? names.Select(JsonPointer.Name)).Distinct(StringComparer.Ordinal).ToList();
        if (!value.TryGetProperty(property, out var tag) || tag.ValueKind != JsonValueKind.String)
        {
            sink.Add(pointer + "/" + Escape(property), "discriminator", $"property '{property}', a string naming the type: {string.Join(", ", known)}", tag.ValueKind == JsonValueKind.Undefined ? "missing" : Describe(tag));
            return;
        }
        var name = tag.GetString()!;
        string? reference = mapping?.Text(name) is { } mapped
            ? mapped.Contains('/', StringComparison.Ordinal) || mapped.Contains('#', StringComparison.Ordinal) || mapped.Contains('.', StringComparison.Ordinal) ? mapped : "#/components/schemas/" + mapped
            : names.FirstOrDefault(candidate => JsonPointer.Name(candidate) == name);
        if (reference is null)
        {
            sink.Add(pointer + "/" + Escape(property), "discriminator", "one of " + string.Join(", ", known), Quote(name));
            return;
        }
        var (target, problem) = document.Follow(reference, file);
        if (problem is not null)
        {
            sink.Add(pointer, "$ref", reference, problem, ApiContractSeverity.Warning);
            return;
        }
        Check(value, target, pointer, sink, depth + 1);
    }

    // ------------------------------------------------------------------ comparing and describing values

    /// <summary>Whether a value equals one written in the schema, as JSON compares them: 1 and 1.0 are the same number.</summary>
    private static bool Same(JsonElement value, JsonNode? expected) => Canonical(value) == Canonical(expected);

    internal static string Canonical(JsonElement value)
    {
        var builder = new StringBuilder();
        Write(value, builder);
        return builder.ToString();

        static void Write(JsonElement value, StringBuilder builder)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    builder.Append('{');
                    foreach (var property in value.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                    {
                        builder.Append(JsonSerializer.Serialize(property.Name)).Append(':');
                        Write(property.Value, builder);
                        builder.Append(',');
                    }
                    builder.Append('}');
                    break;
                case JsonValueKind.Array:
                    builder.Append('[');
                    foreach (var item in value.EnumerateArray())
                    {
                        Write(item, builder);
                        builder.Append(',');
                    }
                    builder.Append(']');
                    break;
                case JsonValueKind.Number:
                    builder.Append(Parse(value.GetRawText()) is { } number ? Show(number) : value.GetRawText());
                    break;
                case JsonValueKind.String:
                    builder.Append(JsonSerializer.Serialize(value.GetString()));
                    break;
                default:
                    builder.Append(value.GetRawText());
                    break;
            }
        }
    }

    private static string Canonical(JsonNode? node)
    {
        using var document = JsonDocument.Parse(node?.ToJsonString() ?? "null");
        return Canonical(document.RootElement);
    }

    private static string Describe(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => $"an array of {value.GetArrayLength()}",
        JsonValueKind.String => Quote(value.GetString()!),
        _ => value.GetRawText(),
    };

    private static string Quote(string text) => "\"" + (text.Length > 200 ? text[..200] + "…" : text) + "\"";

    internal static string Clip(string text) => text.Length > MaxText ? text[..MaxText] + "…" : text;

    /// <summary>A property name as a JSON pointer segment: ~ and / escaped.</summary>
    internal static string Escape(string name) => name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}[Tt]\d{2}:\d{2}:\d{2}(\.\d+)?([Zz]|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex DateTimeText();

    // A scheme first: on Linux and macOS a bare /path would otherwise pass as a file address.
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*:", RegexOptions.CultureInvariant)]
    private static partial Regex UriText();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex DateText();

    [GeneratedRegex(@"^[^@\s""(),:;<>\[\]\\]+@[^@\s""(),:;<>\[\]\\]+\.[^@\s""(),:;<>\[\]\\.]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailText();
}
