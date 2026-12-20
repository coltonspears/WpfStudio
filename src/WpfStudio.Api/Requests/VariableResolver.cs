using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Requests;

/// <summary>
/// Fills in <c>{{name}}</c> placeholders. The environment wins over the collection, so one collection can be sent to
/// development and production by switching environments. Names starting with <c>$</c> are generated each time:
/// <c>{{$guid}}</c>, <c>{{$timestamp}}</c>, <c>{{$isoTimestamp}}</c> and <c>{{$randomInt}}</c>.
/// </summary>
public sealed partial class VariableResolver
{
    private const int MaxDepth = 8;
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _secretNames = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private List<(string Name, string Value)>? _secretValues;

    public VariableResolver(IEnumerable<KeyValue>? collectionVariables = null, IEnumerable<KeyValue>? environmentVariables = null, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        foreach (var source in new[] { collectionVariables, environmentVariables })
            foreach (var variable in source ?? [])
                if (variable.Enabled && variable.Key.Trim().Length > 0)
                {
                    _values[variable.Key.Trim()] = variable.Value;
                    if (variable.Secret) _secretNames.Add(variable.Key.Trim());
                }
    }

    public static VariableResolver Empty { get; } = new();

    /// <summary>Names used in the text that have no value, so a request can say what is missing before it is sent.</summary>
    public IReadOnlyList<string> Unresolved(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        var missing = new List<string>();
        foreach (Match match in Placeholder().Matches(text))
        {
            var name = match.Groups["name"].Value.Trim();
            if (!name.StartsWith('$') && !_values.ContainsKey(name) && !missing.Contains(name)) missing.Add(name);
        }
        return missing;
    }

    public bool TryGet(string name, out string value) => _values.TryGetValue(name, out value!);

    /// <summary>
    /// Puts the <c>{{name}}</c> back wherever the value of a secret variable appears, so text built from resolved values,
    /// such as a test's description or why it failed, can be shown and saved in reports.
    /// </summary>
    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text) || _secretNames.Count == 0) return text ?? "";
        _secretValues ??= _secretNames.Select(name => (Name: name, Value: Resolve(_values[name])))
            .Where(secret => secret.Value.Length > 0).OrderByDescending(secret => secret.Value.Length).ToList();
        foreach (var (name, value) in _secretValues)
            foreach (var form in new[] { value, value.Trim(), value.Replace("\r", "", StringComparison.Ordinal).Replace('\n', ' ').Trim() }.Distinct(StringComparer.Ordinal))
                if (form.Length > 0) text = RedactValue(text, form, "{{" + name + "}}");
        return text;
    }

    // Replaces the value, and the start of a long one cut short for display: any run of its first 32 characters or more.
    private static string RedactValue(string text, string value, string placeholder)
    {
        const int Telling = 32;
        var probe = value.Length > Telling ? value[..Telling] : value;
        var at = text.IndexOf(probe, StringComparison.Ordinal);
        while (at >= 0)
        {
            var length = probe.Length;
            while (length < value.Length && at + length < text.Length && text[at + length] == value[length]) length++;
            text = string.Concat(text.AsSpan(0, at), placeholder, text.AsSpan(at + length));
            at = text.IndexOf(probe, at + placeholder.Length, StringComparison.Ordinal);
        }
        return text;
    }

    /// <summary>Replaces every known placeholder; unknown ones stay as typed so the problem is visible in what is sent.</summary>
    public string Resolve(string? text) => Resolve(text, 0);

    private string Resolve(string? text, int depth)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("{{", StringComparison.Ordinal)) return text ?? "";
        return Placeholder().Replace(text, match =>
        {
            var name = match.Groups["name"].Value.Trim();
            if (name.StartsWith('$')) return Dynamic(name) ?? match.Value;
            // A variable may refer to others ({{baseUrl}} = {{scheme}}://{{host}}), but not forever.
            return _values.TryGetValue(name, out var value) ? depth < MaxDepth ? Resolve(value, depth + 1) : value : match.Value;
        });
    }

    private string? Dynamic(string name) => name switch
    {
        "$guid" or "$uuid" or "$randomUUID" => Guid.NewGuid().ToString(),
        "$timestamp" => _time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        "$isoTimestamp" => _time.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
        "$randomInt" => RandomNumberGenerator.GetInt32(0, 1001).ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    [GeneratedRegex(@"\{\{(?<name>[^{}]+)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    /// <summary>
    /// Encodes the characters a URL component may not contain, leaving <c>%XX</c> escapes someone already typed alone. In a
    /// path segment <c>/</c> and <c>?</c> are encoded too, so a parameter's value stays one segment.
    /// </summary>
    public static string EncodeUrlComponent(string value, bool pathSegment = false, bool spaceAsPlus = false)
    {
        var builder = new StringBuilder(value.Length + 8);
        var bytes = new byte[4];
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '%' && i + 2 < value.Length && Uri.IsHexDigit(value[i + 1]) && Uri.IsHexDigit(value[i + 2]))
            {
                builder.Append(c);
                continue;
            }
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~' or '!' or '$' or '\'' or '(' or ')' or '*' or ',' or ';' or ':' or '@')
            {
                builder.Append(c);
                continue;
            }
            if (c is '/' or '?' && !pathSegment)
            {
                builder.Append(c);
                continue;
            }
            if (c == ' ' && spaceAsPlus)
            {
                builder.Append('+');
                continue;
            }
            var length = char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])
                ? Encoding.UTF8.GetBytes(value.AsSpan(i++, 2), bytes)
                : Encoding.UTF8.GetBytes(value.AsSpan(i, 1), bytes);
            for (var b = 0; b < length; b++) builder.Append('%').Append(bytes[b].ToString("X2", CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }
}
