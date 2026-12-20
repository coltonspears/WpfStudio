using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Testing;

/// <summary>How one test went: what it checked in words, what it found, and why it failed.</summary>
public sealed record TestResult(ResponseTest Test, string Description, bool Passed, string Actual, string Message);

/// <summary>What a capture took from the response, or why it took nothing.</summary>
public sealed record CaptureResult(ResponseCapture Capture, bool Captured, string Value, string Message)
{
    /// <summary>The variable it went into is a secret, so the value is not shown.</summary>
    public bool Secret { get; init; } = Capture.Secret;
    public string DisplayValue => !Captured ? "" : Secret ? "••••••••" : ResponseChecks.Shorten(Value);
}

/// <summary>The tests and captures of one response.</summary>
public sealed record ChecksOutcome(IReadOnlyList<TestResult> Tests, IReadOnlyList<CaptureResult> Captures)
{
    public static ChecksOutcome Empty { get; } = new([], []);
    public int Passed => Tests.Count(test => test.Passed);
    public int Failed => Tests.Count - Passed;
    public bool AllPassed => Failed == 0;
    /// <summary>"4 of 5 tests passed", or empty when the request has no tests.</summary>
    public string Summary => Tests.Count == 0 ? "" : Failed == 0 ? Tests.Count == 1 ? "1 test passed" : $"All {Tests.Count} tests passed" : $"{Passed} of {Tests.Count} tests passed";
}

/// <summary>
/// Runs a request's tests against a response and works out what its captures take from it. Nothing here runs a
/// script: every check is one of a fixed set, so a collection from someone else can do no more than look at the
/// response. Bodies can be huge and patterns hostile, so JSON is read only up to <see cref="MaxJsonBytes"/> and every
/// regular expression stops after <see cref="RegexTimeout"/>.
/// </summary>
public static class ResponseChecks
{
    public const int MaxJsonBytes = 32 * 1024 * 1024;
    public const int MaxCapturedCharacters = 256 * 1024;
    public const int MaxShownCharacters = 200;
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    public static ChecksOutcome Evaluate(ApiRequest request, ApiResponse response, VariableResolver variables)
    {
        if (request.Tests.Count == 0 && request.Captures.Count == 0) return ChecksOutcome.Empty;
        using var body = new JsonBody(response);
        var tests = request.Tests.Where(test => test.Enabled).Select(test => Run(test, response, body, variables)).ToList();
        var captures = request.Captures.Where(capture => capture.Enabled && capture.Variable.Trim().Length > 0).Select(capture => Run(capture, response, body, variables)).ToList();
        return new ChecksOutcome(tests, captures);
    }

    /// <summary>
    /// Stores what was captured in <paramref name="variables"/>: an existing variable of that name gets the value and
    /// stays a secret if it was one, a new one is added. Returns the results with their secrecy as stored, and whether
    /// anything changed.
    /// </summary>
    public static IReadOnlyList<CaptureResult> Apply(IReadOnlyList<CaptureResult> captures, List<KeyValue> variables, out bool changed)
    {
        changed = false;
        var applied = new List<CaptureResult>(captures.Count);
        foreach (var capture in captures)
        {
            if (!capture.Captured)
            {
                applied.Add(capture);
                continue;
            }
            var name = capture.Capture.Variable.Trim();
            var existing = variables.FirstOrDefault(variable => variable.Key.Trim() == name);
            if (existing is null)
            {
                variables.Add(existing = new KeyValue(name, capture.Value) { Secret = capture.Capture.Secret, Description = "Captured from a response" });
                changed = true;
            }
            else if (existing.Value != capture.Value || !existing.Enabled || capture.Capture.Secret && !existing.Secret)
            {
                existing.Value = capture.Value;
                existing.Enabled = true;
                existing.Secret |= capture.Capture.Secret;
                changed = true;
            }
            applied.Add(capture with { Secret = existing.Secret });
        }
        return applied;
    }

    // ------------------------------------------------------------------ tests

    private static TestResult Run(ResponseTest test, ApiResponse response, JsonBody body, VariableResolver variables)
    {
        var resolved = new ResponseTest { Enabled = true, Subject = test.Subject, Operator = test.Operator, Target = variables.Resolve(test.Target).Trim(), Expected = variables.Resolve(test.Expected) };
        // Evaluated with the values, but described with secret variables as their {{name}}: results are shown and exported.
        var description = variables.Redact(ResponseTestRules.Describe(resolved));
        TestResult Pass(string actual) => new(test, description, true, variables.Redact(Shorten(actual)), "");
        TestResult Fail(string actual, string message) => new(test, description, false, variables.Redact(Shorten(actual)), variables.Redact(message));
        if (!ResponseTestRules.OperatorsFor(test.Subject).Contains(test.Operator))
            return Fail("", $"'{ResponseTestRules.Label(test.Operator, test.Subject)}' cannot be asked of the {ResponseTestRules.Label(test.Subject).ToLowerInvariant()}. Choose another comparison.");
        var expected = resolved.Expected;
        try
        {
            switch (test.Subject)
            {
                case TestSubject.Status:
                {
                    var status = response.StatusCode;
                    var actual = status.ToString(CultureInfo.InvariantCulture);
                    if (test.Operator == TestOperator.IsSuccess) return status is >= 200 and < 300 ? Pass(actual) : Fail(actual, $"The status was {status} {response.ReasonPhrase}, not a 2xx success.");
                    if (test.Operator == TestOperator.OneOf)
                    {
                        var allowed = expected.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        if (allowed.Length == 0) return Fail(actual, "List the statuses to accept, such as 200, 201 or 2xx.");
                        return allowed.Any(entry => StatusMatches(status, entry)) ? Pass(actual) : Fail(actual, $"The status was {status}, which is not one of {string.Join(", ", allowed)}.");
                    }
                    if (!int.TryParse(expected.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var code)) return Fail(actual, $"'{expected.Trim()}' is not a status code. Enter a number such as 200.");
                    return test.Operator switch
                    {
                        TestOperator.Equals => status == code ? Pass(actual) : Fail(actual, $"Expected {code} but the status was {status} {response.ReasonPhrase}."),
                        TestOperator.NotEquals => status != code ? Pass(actual) : Fail(actual, $"The status was {status}, which it should not be."),
                        _ => status < code ? Pass(actual) : Fail(actual, $"The status was {status}, not less than {code}."),
                    };
                }
                case TestSubject.ResponseTime:
                {
                    var actual = response.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms";
                    if (!TryNumber(expected, out var limit)) return Fail(actual, $"'{expected.Trim()}' is not a number of milliseconds.");
                    return response.ElapsedMilliseconds < limit ? Pass(actual) : Fail(actual, $"The response took {response.ElapsedMilliseconds:N0} ms, not below {limit:0.##} ms.");
                }
                case TestSubject.Header:
                {
                    if (resolved.Target.Length == 0) return Fail("", "Choose the header to check.");
                    var values = response.Headers.Where(header => header.Key.Equals(resolved.Target, StringComparison.OrdinalIgnoreCase)).Select(header => header.Value).ToList();
                    var actual = string.Join(", ", values);
                    if (test.Operator == TestOperator.NotExists) return values.Count == 0 ? Pass("") : Fail(actual, $"The response has a {resolved.Target} header.");
                    if (values.Count == 0) return Fail("", $"The response has no {resolved.Target} header.");
                    // Header values are mostly case-insensitive tokens (media types, cache directives), so comparisons ignore case.
                    return test.Operator switch
                    {
                        TestOperator.Exists => Pass(actual),
                        TestOperator.Equals => values.Any(value => value.Trim().Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase)) ? Pass(actual) : Fail(actual, $"Expected '{expected.Trim()}' but {resolved.Target} was '{actual}'."),
                        TestOperator.Contains => values.Any(value => value.Contains(expected.Trim(), StringComparison.OrdinalIgnoreCase)) ? Pass(actual) : Fail(actual, $"{resolved.Target} was '{actual}', which does not contain '{expected.Trim()}'."),
                        _ => Matches(actual, expected, out var problem) ? Pass(actual) : Fail(actual, problem ?? $"{resolved.Target} was '{actual}', which the pattern does not match."),
                    };
                }
                case TestSubject.Body:
                {
                    var text = response.Text;
                    return test.Operator switch
                    {
                        TestOperator.Contains => expected.Length > 0 && text.Contains(expected, StringComparison.Ordinal) ? Pass(text) : Fail(text, expected.Length == 0 ? "Enter the text the body should contain." : $"The body does not contain '{Shorten(expected)}'."),
                        TestOperator.NotContains => expected.Length > 0 && !text.Contains(expected, StringComparison.Ordinal) ? Pass(text) : Fail(text, expected.Length == 0 ? "Enter the text the body should not contain." : $"The body contains '{Shorten(expected)}'."),
                        TestOperator.Equals => text.Trim() == expected.Trim() ? Pass(text) : Fail(text, "The body is not exactly the expected text."),
                        _ => Matches(text, expected, out var problem) ? Pass(text) : Fail(text, problem ?? "The pattern does not match the body."),
                    };
                }
                default:
                    return RunJson(test, resolved, body, Pass, Fail);
            }
        }
        catch (InvalidOperationException exception)
        {
            return Fail("", exception.Message);
        }
    }

    private static TestResult RunJson(ResponseTest test, ResponseTest resolved, JsonBody body, Func<string, TestResult> pass, Func<string, string, TestResult> fail)
    {
        if (!JsonPath.TryParse(resolved.Target, out var path, out var pathError)) return fail("", pathError);
        if (!body.TryGet(out var root, out var jsonError)) return fail("", jsonError);
        var matches = path!.Select(root);
        var found = matches.Count > 0;
        var expected = resolved.Expected;
        var actual = !found ? "" : path.IsDefinite ? TextOf(matches[0]) : ListText(matches);
        if (test.Operator == TestOperator.NotExists) return !found ? pass("") : fail(actual, $"{path.Text} exists.");
        if (!found) return fail("", $"Nothing is at {path.Text} in the response.");
        if (test.Operator == TestOperator.Exists) return pass(actual);
        var single = path.IsDefinite ? matches[0] : (JsonElement?)null;
        switch (test.Operator)
        {
            case TestOperator.Equals or TestOperator.NotEquals:
            {
                var equal = single is { } value ? ValueEquals(value, expected) : ListEquals(matches, expected);
                if (test.Operator == TestOperator.Equals) return equal ? pass(actual) : fail(actual, $"Expected {Shorten(expected.Trim())} but {path.Text} was {Shorten(actual)}.");
                return !equal ? pass(actual) : fail(actual, $"{path.Text} was {Shorten(actual)}, which it should not be.");
            }
            case TestOperator.Contains or TestOperator.NotContains:
            {
                var contains = single is { } value ? ValueContains(value, expected) : matches.Any(match => ValueEquals(match, expected));
                if (test.Operator == TestOperator.Contains) return contains ? pass(actual) : fail(actual, $"{path.Text} does not contain {Shorten(expected.Trim())}.");
                return !contains ? pass(actual) : fail(actual, $"{path.Text} contains {Shorten(expected.Trim())}.");
            }
            case TestOperator.Matches:
                return Matches(FullText(single, matches), expected, out var problem) ? pass(actual) : fail(actual, problem ?? $"{path.Text} was {Shorten(actual)}, which the pattern does not match.");
            case TestOperator.HasType:
            {
                var type = single is { } value ? TypeOf(value) : "array";
                var wanted = expected.Trim().ToLowerInvariant();
                if (!ResponseTestRules.JsonTypes.Contains(wanted)) return fail(type, $"'{expected.Trim()}' is not a JSON type. Choose one of {string.Join(", ", ResponseTestRules.JsonTypes)}.");
                // Every integer is a number too.
                return type == wanted || wanted == "number" && type == "integer" ? pass(type) : fail(type, $"{path.Text} is {Article(type)} {type}, not {Article(wanted)} {wanted}.");
            }
            case TestOperator.HasLength:
            {
                if (!int.TryParse(expected.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var wanted)) return fail(actual, $"'{expected.Trim()}' is not a length. Enter a whole number.");
                int? length = single is not { } value ? matches.Count : value.ValueKind switch
                {
                    JsonValueKind.Array => value.GetArrayLength(),
                    JsonValueKind.String => value.GetString()!.Length,
                    JsonValueKind.Object => value.EnumerateObject().Count(),
                    _ => null,
                };
                if (length is null) return fail(actual, $"{path.Text} is {Article(TypeOf(single!.Value))} {TypeOf(single.Value)}, which has no length.");
                var shown = length.Value.ToString(CultureInfo.InvariantCulture);
                return length == wanted ? pass(shown) : fail(shown, $"{path.Text} has length {shown}, not {wanted}.");
            }
            default:
            {
                if (single is not { } value || !TryNumber(value.ValueKind == JsonValueKind.String ? value.GetString()! : value.ValueKind == JsonValueKind.Number ? value.GetRawText() : "", out var number))
                    return fail(actual, $"{path.Text} is not a number.");
                if (!TryNumber(expected, out var limit)) return fail(actual, $"'{expected.Trim()}' is not a number.");
                var holds = test.Operator == TestOperator.GreaterThan ? number > limit : number < limit;
                return holds ? pass(actual) : fail(actual, $"{path.Text} was {actual}, not {(test.Operator == TestOperator.GreaterThan ? "greater" : "less")} than {expected.Trim()}.");
            }
        }
    }

    private static bool StatusMatches(int status, string entry) =>
        int.TryParse(entry, NumberStyles.None, CultureInfo.InvariantCulture, out var code) ? status == code
        : entry.Length == 3 && char.IsAsciiDigit(entry[0]) && entry.EndsWith("xx", StringComparison.OrdinalIgnoreCase) && status / 100 == entry[0] - '0';

    private static bool TryNumber(string text, out decimal number) => decimal.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);

    private static string Article(string type) => type is "array" or "object" or "integer" ? "an" : "a";

    /// <summary>A pattern someone typed against text a server sent: neither is trusted, so a bad pattern and a slow one both become a failed test.</summary>
    private static bool Matches(string text, string pattern, out string? problem)
    {
        problem = null;
        if (pattern.Length == 0)
        {
            problem = "Enter the regular expression to match.";
            return false;
        }
        try
        {
            return Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant, RegexTimeout);
        }
        catch (RegexMatchTimeoutException)
        {
            problem = "The pattern took longer than a second on this response. Simplify it, or anchor it with ^.";
            return false;
        }
        catch (ArgumentException exception)
        {
            problem = "The pattern is not a regular expression: " + exception.Message;
            return false;
        }
    }

    // ------------------------------------------------------------------ JSON values

    /// <summary>A value as the text a person compares with: a string without its quotes, anything else as compact JSON.</summary>
    internal static string TextOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        _ => JsonSerializer.Serialize(value, Compact),
    };

    // Only as much as is shown: a wildcard can match thousands of values.
    private static string ListText(IReadOnlyList<JsonElement> matches)
    {
        var builder = new StringBuilder("[");
        for (var i = 0; i < matches.Count && builder.Length <= MaxShownCharacters; i++)
        {
            if (i > 0) builder.Append(',');
            builder.Append(matches[i].ValueKind == JsonValueKind.String ? JsonSerializer.Serialize(matches[i], Compact) : TextOf(matches[i]));
        }
        return builder.Append(']').ToString();
    }

    private static string FullText(JsonElement? single, IReadOnlyList<JsonElement> matches) =>
        single is { } value ? TextOf(value) : "[" + string.Join(",", matches.Select(match => JsonSerializer.Serialize(match, Compact))) + "]";

    internal static string TypeOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => "string",
        JsonValueKind.Number => value.TryGetDecimal(out var number) && decimal.Truncate(number) == number || value.TryGetInt64(out _) ? "integer" : "number",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        _ => "null",
    };

    /// <summary>
    /// Whether a value is what was typed. Text compares as text, with or without quotes; numbers by value, so 1.0 equals
    /// 1; objects and arrays by structure, whatever their spacing and property order.
    /// </summary>
    internal static bool ValueEquals(JsonElement value, string expected)
    {
        var trimmed = expected.Trim();
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                var text = value.GetString() ?? "";
                return text == expected || text == trimmed || trimmed.Length >= 2 && trimmed[0] == '"' && TryParse(trimmed, out var quoted) && quoted.ValueKind == JsonValueKind.String && quoted.GetString() == text;
            case JsonValueKind.Number:
                return value.TryGetDecimal(out var number) && TryNumber(trimmed, out var wanted) ? number == wanted : value.GetRawText() == trimmed;
            case JsonValueKind.True:
                return trimmed.Equals("true", StringComparison.OrdinalIgnoreCase);
            case JsonValueKind.False:
                return trimmed.Equals("false", StringComparison.OrdinalIgnoreCase);
            case JsonValueKind.Null:
                return trimmed.Equals("null", StringComparison.OrdinalIgnoreCase);
            default:
                return TryParse(trimmed, out var structure) && JsonElement.DeepEquals(value, structure);
        }
    }

    private static bool ListEquals(IReadOnlyList<JsonElement> matches, string expected)
    {
        if (!TryParse(expected.Trim(), out var wanted) || wanted.ValueKind != JsonValueKind.Array || wanted.GetArrayLength() != matches.Count) return false;
        var index = 0;
        foreach (var item in wanted.EnumerateArray()) if (!JsonElement.DeepEquals(matches[index++], item)) return false;
        return true;
    }

    private static bool ValueContains(JsonElement value, string expected) => value.ValueKind switch
    {
        JsonValueKind.String => expected.Length > 0 && value.GetString()!.Contains(expected, StringComparison.Ordinal),
        JsonValueKind.Array => value.EnumerateArray().Any(item => ValueEquals(item, expected)),
        JsonValueKind.Object => value.TryGetProperty(expected.Trim(), out _),
        _ => expected.Trim().Length > 0 && TextOf(value).Contains(expected.Trim(), StringComparison.Ordinal),
    };

    // The parsed value outlives its document: Clone copies it out.
    private static bool TryParse(string json, out JsonElement value)
    {
        value = default;
        try
        {
            using var document = JsonDocument.Parse(json, Lenient);
            value = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ captures

    private static CaptureResult Run(ResponseCapture capture, ApiResponse response, JsonBody body, VariableResolver variables)
    {
        CaptureResult Nothing(string message) => new(capture, false, "", message);
        var expression = variables.Resolve(capture.Expression).Trim();
        string value;
        switch (capture.Source)
        {
            case CaptureSource.Status:
                value = response.StatusCode.ToString(CultureInfo.InvariantCulture);
                break;
            case CaptureSource.Body:
                value = response.Text;
                break;
            case CaptureSource.Header:
                if (expression.Length == 0) return Nothing("Choose the header to capture.");
                if (response.Headers.FirstOrDefault(header => header.Key.Equals(expression, StringComparison.OrdinalIgnoreCase)) is not { } found) return Nothing($"The response has no {expression} header.");
                value = found.Value;
                break;
            case CaptureSource.Regex:
                if (expression.Length == 0) return Nothing("Enter a regular expression; its first group is captured.");
                try
                {
                    var match = Regex.Match(response.Text, expression, RegexOptions.CultureInvariant, RegexTimeout);
                    if (!match.Success) return Nothing("The pattern does not match the body.");
                    value = match.Groups.Count > 1 ? match.Groups[1].Value : match.Value;
                }
                catch (RegexMatchTimeoutException)
                {
                    return Nothing("The pattern took longer than a second on this response. Simplify it.");
                }
                catch (ArgumentException exception)
                {
                    return Nothing("The pattern is not a regular expression: " + exception.Message);
                }
                break;
            default:
                if (!JsonPath.TryParse(expression, out var path, out var pathError)) return Nothing(pathError);
                if (!body.TryGet(out var root, out var jsonError)) return Nothing(jsonError);
                var matches = path!.Select(root);
                if (matches.Count == 0) return Nothing($"Nothing is at {path.Text} in the response.");
                // A path that can match several places gives the first, which is what "the token" or "an id" means.
                if (matches[0].ValueKind == JsonValueKind.Null) return Nothing($"{path.Text} is null.");
                value = TextOf(matches[0]);
                break;
        }
        if (value.Length > MaxCapturedCharacters) return Nothing($"The value is {value.Length:N0} characters long, too long to keep in a variable (the limit is {MaxCapturedCharacters / 1024} KB).");
        return new CaptureResult(capture, true, value, "");
    }

    internal static string Shorten(string text)
    {
        var line = text.Length > MaxShownCharacters ? text[..MaxShownCharacters] + "…" : text;
        return line.Replace("\r", "", StringComparison.Ordinal).Replace('\n', ' ');
    }

    /// <summary>The response's body as JSON, read once however many tests and captures ask for it.</summary>
    private sealed class JsonBody(ApiResponse response) : IDisposable
    {
        private JsonDocument? _document;
        private string? _error;

        public bool TryGet(out JsonElement root, out string error)
        {
            root = default;
            if (_document is null && _error is null)
            {
                if (response.Body.Length > MaxJsonBytes) _error = $"The body is {response.Body.Length / (1024 * 1024)} MB, too large to read as JSON for tests (the limit is {MaxJsonBytes / (1024 * 1024)} MB).";
                else if (response.Text.Trim().Length == 0) _error = "The response has no body to read as JSON.";
                else
                {
                    try
                    {
                        _document = JsonDocument.Parse(response.Text, Lenient);
                    }
                    catch (JsonException exception)
                    {
                        _error = "The body is not JSON: " + exception.Message;
                    }
                }
            }
            error = _error ?? "";
            if (_document is null) return false;
            root = _document.RootElement;
            return true;
        }

        public void Dispose() => _document?.Dispose();
    }
}
