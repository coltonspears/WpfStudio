using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Import;

/// <summary>
/// Turns the common lines of Postman test scripts into declared tests and captures, and back. Nothing is run: each line
/// is matched against a short list of patterns, such as <c>pm.response.to.have.status(200)</c> or
/// <c>pm.environment.set("token", pm.response.json().token)</c>, and anything else in a script is left behind.
/// </summary>
public static partial class PostmanScripts
{
    private const int MaxScriptCharacters = 256 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    /// <summary>What a script held, and how much of it became tests and captures.</summary>
    public sealed record Outcome(int Recognized, int Total);

    /// <summary>Adds the tests and captures a Postman test script declares to <paramref name="request"/>.</summary>
    public static Outcome Read(string script, ApiRequest request)
    {
        if (script.Length > MaxScriptCharacters) return new Outcome(0, 1);
        try
        {
            var outcome = ReadCore(script, request);
            // Tests and captures that were turned off in WpfStudio are written as comments; they come back turned off.
            var disabled = Disabled().Matches(script).Select(match => match.Groups["code"].Value).ToList();
            if (disabled.Count == 0) return outcome;
            var aliases = string.Join("\n", Alias().Matches(Comments().Replace(script, match => match.Value.StartsWith('/') ? " " : match.Value)).Select(match => match.Value + ";"));
            var off = new ApiRequest();
            ReadCore(aliases + "\n" + string.Join("\n", disabled), off);
            foreach (var test in off.Tests.Where(test => !request.Tests.Exists(existing => Same(existing, test))))
            {
                test.Enabled = false;
                request.Tests.Add(test);
            }
            foreach (var capture in off.Captures.Where(capture => !request.Captures.Exists(existing => existing.Variable == capture.Variable)))
            {
                capture.Enabled = false;
                request.Captures.Add(capture);
            }
            return outcome;
        }
        catch (RegexMatchTimeoutException)
        {
            return new Outcome(0, 1);
        }
    }

    private static Outcome ReadCore(string script, ApiRequest request)
    {
        // Comments would otherwise match as code.
        var code = Comments().Replace(script, match => match.Value.StartsWith('/') ? " " : match.Value);
        var aliases = Alias().Matches(code).Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        var found = new List<(int Index, ResponseTest? Test, ResponseCapture? Capture)>();
        foreach (Match match in Status().Matches(code))
            found.Add((match.Index, new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.Equals, Expected = match.Groups["code"].Value }, null));
        foreach (Match match in StatusExpect().Matches(code))
            found.Add((match.Index, new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.Equals, Expected = match.Groups["code"].Value }, null));
        foreach (Match match in StatusCompare().Matches(code))
            found.Add((match.Index, new ResponseTest { Subject = TestSubject.Status, Operator = match.Groups["op"].Value == "be.below" ? TestOperator.LessThan : TestOperator.NotEquals, Expected = match.Groups["code"].Value }, null));
        foreach (Match match in StatusOneOf().Matches(code))
            found.Add((match.Index, new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.OneOf, Expected = string.Join(", ", match.Groups["codes"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) }, null));
        foreach (Match match in StatusOk().Matches(code))
            found.Add((match.Index, match.Groups["kind"].Value == "ok"
                ? new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.Equals, Expected = "200" }
                : new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.IsSuccess }, null));
        foreach (Match match in ResponseTime().Matches(code))
            found.Add((match.Index, new ResponseTest { Subject = TestSubject.ResponseTime, Operator = TestOperator.LessThan, Expected = match.Groups["ms"].Value }, null));
        foreach (Match match in HeaderCheck().Matches(code))
            found.Add((match.Index, match.Groups["value"].Success
                ? new ResponseTest { Subject = TestSubject.Header, Target = Unquote(match.Groups["name"].Value), Operator = TestOperator.Equals, Expected = Unquote(match.Groups["value"].Value) }
                : new ResponseTest { Subject = TestSubject.Header, Target = Unquote(match.Groups["name"].Value), Operator = match.Groups["not"].Success ? TestOperator.NotExists : TestOperator.Exists }, null));
        foreach (Match match in HeaderIncludes().Matches(code))
            found.Add((match.Index, new ResponseTest { Subject = TestSubject.Header, Target = Unquote(match.Groups["name"].Value), Operator = TestOperator.Contains, Expected = Unquote(match.Groups["text"].Value) }, null));
        foreach (Match match in BodyIncludes().Matches(code))
            found.Add((match.Index, new ResponseTest { Subject = TestSubject.Body, Operator = match.Groups["not"].Success ? TestOperator.NotContains : TestOperator.Contains, Expected = Unquote(match.Groups["text"].Value) }, null));
        foreach (Match match in JsonExpect().Matches(code))
        {
            if (JsonPathOf(match.Groups["expr"].Value, aliases) is not { } path) continue;
            var assertion = Regex.Replace(match.Groups["assertion"].Value, @"\s+", "", RegexOptions.None, Timeout);
            var argument = match.Groups["argument"].Value.Trim();
            ResponseTest? test = assertion switch
            {
                "to.exist" or "to.not.be.undefined" => new ResponseTest { Operator = TestOperator.Exists },
                "to.not.exist" or "to.be.undefined" => new ResponseTest { Operator = TestOperator.NotExists },
                "to.eql" or "to.equal" or "to.eq" or "to.be.equal" when Literal(argument) is { } literal => new ResponseTest { Operator = TestOperator.Equals, Expected = literal },
                "to.not.eql" or "to.not.equal" or "to.not.eq" when Literal(argument) is { } literal => new ResponseTest { Operator = TestOperator.NotEquals, Expected = literal },
                "to.include" or "to.contain" or "to.have.string" when Literal(argument) is { } literal => new ResponseTest { Operator = TestOperator.Contains, Expected = literal },
                "to.be.a" or "to.be.an" when Literal(argument) is { } type && ResponseTestRules.JsonTypes.Contains(type) => new ResponseTest { Operator = TestOperator.HasType, Expected = type },
                "to.have.lengthOf" or "to.have.length" when int.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out var length) => new ResponseTest { Operator = TestOperator.HasLength, Expected = length.ToString(CultureInfo.InvariantCulture) },
                "to.be.above" when decimal.TryParse(argument, NumberStyles.Float, CultureInfo.InvariantCulture, out _) => new ResponseTest { Operator = TestOperator.GreaterThan, Expected = argument },
                "to.be.below" when decimal.TryParse(argument, NumberStyles.Float, CultureInfo.InvariantCulture, out _) => new ResponseTest { Operator = TestOperator.LessThan, Expected = argument },
                "to.match" when Pattern(argument) is { } pattern => new ResponseTest { Operator = TestOperator.Matches, Expected = pattern },
                _ => null,
            };
            if (test is null) continue;
            test.Subject = TestSubject.JsonValue;
            test.Target = path;
            found.Add((match.Index, test, null));
        }
        foreach (Match match in SetVariable().Matches(code))
        {
            var name = Unquote(match.Groups["name"].Value);
            var value = match.Groups["value"].Value.Trim();
            ResponseCapture? capture = null;
            if (JsonPathOf(value, aliases) is { } path) capture = new ResponseCapture { Source = CaptureSource.JsonValue, Expression = path };
            else if (HeaderGet().Match(value) is { Success: true } header) capture = new ResponseCapture { Source = CaptureSource.Header, Expression = Unquote(header.Groups["name"].Value) };
            else if (Regex.IsMatch(value, @"^pm\.response\.text\(\)$|^responseBody$", RegexOptions.None, Timeout)) capture = new ResponseCapture { Source = CaptureSource.Body };
            else if (Regex.IsMatch(value, @"^pm\.response\.code$|^responseCode\.code$", RegexOptions.None, Timeout)) capture = new ResponseCapture { Source = CaptureSource.Status };
            if (capture is null || name.Trim().Length == 0) continue;
            capture.Variable = name.Trim();
            capture.Secret = LooksSecret(capture.Variable);
            found.Add((match.Index, null, capture));
        }
        foreach (var (_, test, capture) in found.OrderBy(entry => entry.Index))
        {
            if (test is not null && !request.Tests.Exists(existing => Same(existing, test))) request.Tests.Add(test);
            if (capture is not null && !request.Captures.Exists(existing => existing.Variable == capture.Variable)) request.Captures.Add(capture);
        }
        // What a person would count as one check each: every pm.test, every variable set, every legacy tests[…] line.
        var total = Math.Max(TestBlock().Count(code) + SetCall().Count(code) + LegacyTest().Count(code), 1);
        // A pm.test counts once however many of its assertions were understood; a variable set counts on its own.
        var blocks = TestBlock().Matches(code).Select(match => match.Index).ToList();
        var recognized = found.Where(entry => entry.Capture is not null).Count()
            + found.Where(entry => entry.Test is not null).Select(entry => blocks.LastOrDefault(start => start <= entry.Index, -1 - entry.Index)).Distinct().Count();
        return new Outcome(Math.Min(total, recognized), total);
    }

    private static bool Same(ResponseTest a, ResponseTest b) => a.Subject == b.Subject && a.Operator == b.Operator && a.Target == b.Target && a.Expected == b.Expected;

    /// <summary>A variable whose name says it holds a credential is created as a secret.</summary>
    public static bool LooksSecret(string name) =>
        new[] { "token", "secret", "password", "passwd", "pwd", "key", "cookie", "session", "credential", "jwt", "auth", "bearer", "signature" }.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>pm.response.json().a[0]["b"], or alias.a.b where alias holds pm.response.json(): the JSON path it reads.</summary>
    private static string? JsonPathOf(string expression, HashSet<string> aliases)
    {
        var match = JsonExpression().Match(expression.Trim());
        if (!match.Success) return null;
        var root = match.Groups["root"].Value;
        if (!(root.StartsWith("pm.response.json()", StringComparison.Ordinal) || root.StartsWith("JSON.parse(responseBody)", StringComparison.Ordinal) || aliases.Contains(root))) return null;
        var path = new StringBuilder("$");
        foreach (Capture step in match.Groups["step"].Captures)
        {
            var text = step.Value.Trim();
            if (text.StartsWith('.')) path.Append(Testing.JsonPath.Child("", text[1..]));
            else if (text.Trim('[', ']').Trim() is var inner && int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out var index)) path.Append('[').Append(index.ToString(CultureInfo.InvariantCulture)).Append(']');
            else path.Append(Testing.JsonPath.Child("", Unquote(inner)));
        }
        return path.ToString();
    }

    private static string? Literal(string text)
    {
        if (text.Length == 0) return null;
        if (text[0] is '"' or '\'') return text.Length >= 2 && text[^1] == text[0] ? Unquote(text) : null;
        if (text is "true" or "false" or "null") return text;
        return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? text : null;
    }

    /// <summary>/pattern/ with no flags, as a regular expression.</summary>
    private static string? Pattern(string text) => text.Length >= 2 && text[0] == '/' && text[^1] == '/' ? text[1..^1].Replace("\\/", "/", StringComparison.Ordinal) : null;

    private static string Unquote(string text)
    {
        text = text.Trim();
        if (text.Length < 2 || text[0] is not ('"' or '\'') || text[^1] != text[0]) return text;
        var inner = text[1..^1];
        if (text[0] == '\'') inner = inner.Replace("\\'", "'", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        try
        {
            return JsonSerializer.Deserialize<string>("\"" + inner + "\"") ?? inner;
        }
        catch (JsonException)
        {
            return inner;
        }
    }

    // ------------------------------------------------------------------ writing

    /// <summary>
    /// The request's tests and captures as a Postman test script, so they still run after an export. A test with no
    /// Postman equivalent is written as a comment starting with <see cref="NotConverted"/>; one that is turned off is
    /// written as a comment starting with <see cref="DisabledPrefix"/>, which <see cref="Read"/> brings back turned off.
    /// </summary>
    public static IReadOnlyList<string> Write(ApiRequest request)
    {
        var lines = new List<string>();
        var tests = request.Tests;
        var captures = request.Captures.Where(capture => capture.Variable.Trim().Length > 0).ToList();
        if (tests.Exists(test => test.Subject == TestSubject.JsonValue) || captures.Exists(capture => capture.Source == CaptureSource.JsonValue)) lines.Add("const json = pm.response.json();");
        foreach (var test in tests)
        {
            var name = Js(ResponseTestRules.Describe(test));
            if (Assertion(test) is not { } assertion) lines.Add(NotConverted + ResponseTestRules.Describe(test).ReplaceLineEndings(" "));
            else if (test.Enabled) lines.AddRange([$"pm.test({name}, function () {{", "    " + assertion + ";", "});"]);
            else lines.Add(DisabledPrefix + $"pm.test({name}, function () {{ {assertion}; }});");
        }
        foreach (var capture in captures)
        {
            var value = capture.Source switch
            {
                CaptureSource.JsonValue => Testing.JsonPath.TryParse(capture.Expression, out var path, out _) ? path!.ToJavaScript("json") : null,
                CaptureSource.Header => $"pm.response.headers.get({Js(capture.Expression.Trim())})",
                CaptureSource.Body => "pm.response.text()",
                CaptureSource.Status => "pm.response.code",
                _ => null,
            };
            if (value is null) lines.Add(NotConverted + "capture into " + capture.Variable.Trim().ReplaceLineEndings(" "));
            else lines.Add((capture.Enabled ? "" : DisabledPrefix) + $"pm.collectionVariables.set({Js(capture.Variable.Trim())}, {value});");
        }
        return lines;
    }

    /// <summary>How <see cref="Write"/> starts the comment for a test or capture that has no Postman equivalent.</summary>
    public const string NotConverted = "// Not converted from WpfStudio: ";

    /// <summary>How <see cref="Write"/> starts the line for a test or capture that is turned off.</summary>
    public const string DisabledPrefix = "// Disabled in WpfStudio: ";

    private static string? Assertion(ResponseTest test)
    {
        var expected = test.Expected.Trim();
        switch (test.Subject)
        {
            case TestSubject.Status:
                return test.Operator switch
                {
                    TestOperator.Equals when IsInteger(expected) => $"pm.response.to.have.status({expected})",
                    TestOperator.NotEquals when IsInteger(expected) => $"pm.expect(pm.response.code).to.not.eql({expected})",
                    TestOperator.IsSuccess => "pm.response.to.be.success",
                    TestOperator.LessThan when IsInteger(expected) => $"pm.expect(pm.response.code).to.be.below({expected})",
                    TestOperator.OneOf when expected.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries) is var codes && codes.All(IsInteger) => $"pm.expect(pm.response.code).to.be.oneOf([{string.Join(", ", codes)}])",
                    _ => null,
                };
            case TestSubject.ResponseTime:
                return decimal.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? $"pm.expect(pm.response.responseTime).to.be.below({expected})" : null;
            case TestSubject.Header:
                var header = Js(test.Target.Trim());
                return test.Operator switch
                {
                    TestOperator.Exists => $"pm.response.to.have.header({header})",
                    TestOperator.NotExists => $"pm.response.to.not.have.header({header})",
                    TestOperator.Equals => $"pm.response.to.have.header({header}, {Js(expected)})",
                    TestOperator.Contains => $"pm.expect(pm.response.headers.get({header})).to.include({Js(expected)})",
                    _ => null,
                };
            case TestSubject.Body:
                return test.Operator switch
                {
                    TestOperator.Contains => $"pm.expect(pm.response.text()).to.include({Js(test.Expected)})",
                    TestOperator.NotContains => $"pm.expect(pm.response.text()).to.not.include({Js(test.Expected)})",
                    _ => null,
                };
            default:
                if (!Testing.JsonPath.TryParse(test.Target, out var path, out _) || path!.ToJavaScript("json") is not { } value) return null;
                return test.Operator switch
                {
                    TestOperator.Exists => $"pm.expect({value}).to.exist",
                    TestOperator.NotExists => $"pm.expect({value}).to.not.exist",
                    TestOperator.Equals => $"pm.expect({value}).to.eql({JsValue(expected)})",
                    TestOperator.NotEquals => $"pm.expect({value}).to.not.eql({JsValue(expected)})",
                    TestOperator.Contains => $"pm.expect({value}).to.include({JsValue(expected)})",
                    TestOperator.HasType when ResponseTestRules.JsonTypes.Contains(expected) && expected is not ("integer" or "null") => $"pm.expect({value}).to.be.{(expected is "array" or "object" ? "an" : "a")}({Js(expected)})",
                    TestOperator.HasLength when IsInteger(expected) => $"pm.expect({value}).to.have.lengthOf({expected})",
                    TestOperator.GreaterThan when decimal.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out _) => $"pm.expect({value}).to.be.above({expected})",
                    TestOperator.LessThan when decimal.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out _) => $"pm.expect({value}).to.be.below({expected})",
                    _ => null,
                };
        }
    }

    private static bool IsInteger(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

    private static string Js(string text) => JsonSerializer.Serialize(text);

    /// <summary>A number, true, false or null as itself; anything else as a string.</summary>
    private static string JsValue(string text) => text is "true" or "false" or "null" || decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _) && !text.StartsWith('+') ? text : Js(text);

    // ------------------------------------------------------------------ patterns

    private const string Str = """(?:"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)*')""";

    [GeneratedRegex("""//[^\n]*|/\*[\s\S]*?\*/|"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)*'""", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Comments();

    [GeneratedRegex(@"(?:var|let|const)\s+(?<name>[A-Za-z_$][\w$]*)\s*=\s*(?:pm\.response\.json\(\)|JSON\.parse\(\s*responseBody\s*\))", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Alias();

    [GeneratedRegex(@"pm\.response\.to\.have\.status\(\s*(?<code>\d{3})\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Status();

    [GeneratedRegex(@"pm\.expect\(\s*pm\.response\.code\s*\)\s*\.to\.(?:eql|equal|eq|be\.equal)\(\s*(?<code>\d{3})\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StatusExpect();

    [GeneratedRegex(@"pm\.expect\(\s*pm\.response\.code\s*\)\s*\.to\.(?<op>not\.eql|be\.below)\(\s*(?<code>\d+)\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StatusCompare();

    [GeneratedRegex(@"^[ \t]*// Disabled in WpfStudio: (?<code>[^\n]*)$", RegexOptions.CultureInvariant | RegexOptions.Multiline, 1000)]
    private static partial Regex Disabled();

    [GeneratedRegex(@"pm\.expect\(\s*pm\.response\.headers\.get\(\s*(?<name>" + Str + @")\s*\)\s*\)\s*\.to\.(?:include|contain)\(\s*(?<text>" + Str + @")\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HeaderIncludes();

    [GeneratedRegex(@"pm\.expect\(\s*pm\.response\.code\s*\)\s*\.to\.be\.oneOf\(\s*\[(?<codes>[\d,\s]+)\]\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StatusOneOf();

    [GeneratedRegex(@"pm\.response\.to\.be\.(?<kind>ok|success)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StatusOk();

    [GeneratedRegex(@"pm\.expect\(\s*pm\.response\.responseTime\s*\)\s*\.to\.be\.(?:below|lessThan)\(\s*(?<ms>\d+)\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ResponseTime();

    [GeneratedRegex(@"pm\.response\.to\.(?<not>not\.)?have\.header\(\s*(?<name>" + Str + @")\s*(?:,\s*(?<value>" + Str + @")\s*)?\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HeaderCheck();

    [GeneratedRegex(@"pm\.expect\(\s*pm\.response\.text\(\)\s*\)\s*\.to\.(?<not>not\.)?(?:include|contain|have\.string)\(\s*(?<text>" + Str + @")\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex BodyIncludes();

    [GeneratedRegex(@"pm\.expect\(\s*(?<expr>[A-Za-z_$][\w$.]*(?:\(\))?(?:\s*(?:\.[A-Za-z_$][\w$]*|\[\s*(?:\d+|" + Str + @")\s*\]))*)\s*\)\s*\.(?<assertion>to(?:\.\s*(?:not|be|have|an?|eql|equal|eq|include|contain|exist|undefined|lengthOf|length|above|below|match|string)\b)+)\s*(?:\(\s*(?<argument>" + Str + @"|/(?:[^/\\\n]|\\.)+/|-?[\d.]+|true|false|null)\s*\))?", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex JsonExpect();

    [GeneratedRegex(@"^(?<root>pm\.response\.json\(\)|JSON\.parse\(\s*responseBody\s*\)|[A-Za-z_$][\w$]*)(?<step>\s*(?:\.[A-Za-z_$][\w$]*|\[\s*(?:\d+|" + Str + @")\s*\]))*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex JsonExpression();

    [GeneratedRegex(@"pm\.(?:environment|collectionVariables|globals|variables)\.set\(\s*(?<name>" + Str + @")\s*,\s*(?<value>[^;\n]+?)\s*\)\s*(?:;|$|\n)", RegexOptions.CultureInvariant | RegexOptions.Multiline, 1000)]
    private static partial Regex SetVariable();

    [GeneratedRegex(@"^pm\.response\.headers\.get\(\s*(?<name>" + Str + @")\s*\)$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HeaderGet();

    [GeneratedRegex(@"pm\.test\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex TestBlock();

    [GeneratedRegex(@"pm\.(?:environment|collectionVariables|globals|variables)\.set\s*\(|postman\.setEnvironmentVariable\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SetCall();

    [GeneratedRegex(@"\btests\s*\[", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex LegacyTest();
}
