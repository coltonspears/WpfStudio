using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Testing;

/// <summary>
/// Which of a data file's columns the requests of a run refer to as <c>{{name}}</c>, and which variables they use
/// that nothing defines: not the file, not the environment or collection, and not a capture of an earlier request.
/// A request's whole definition is searched (address, parameters, headers, body, sign-in, tests), with the collection's
/// sign-in for requests that inherit it, and variables whose values name other variables are followed.
/// </summary>
public sealed partial class ApiDataRunUsage
{
    // Compact, and with text as typed, so names in any script read as they were written.
    private static readonly JsonSerializerOptions Flat = new(ApiJson.Options) { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly HashSet<string> _used;

    private ApiDataRunUsage(HashSet<string> used, IReadOnlyList<string> columns, IReadOnlyList<string> missing)
    {
        _used = used;
        UsedColumns = columns.Where(used.Contains).ToArray();
        UnusedColumns = columns.Where(column => !used.Contains(column)).ToArray();
        Missing = missing;
    }

    public IReadOnlyList<string> UsedColumns { get; }
    public IReadOnlyList<string> UnusedColumns { get; }
    /// <summary>Names the requests use that nothing defines, in the order the run meets them.</summary>
    public IReadOnlyList<string> Missing { get; }

    public bool IsUsed(string name) => _used.Contains(name);

    public static ApiDataRunUsage Analyze(ApiCollection collection, ApiFolder? folder, ApiEnvironment? environment, IReadOnlyList<string> columns)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var order = new List<string>();
        var captured = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (request, _) in CollectionRunner.Plan(collection, folder))
        {
            foreach (var name in NamesUsedBy(request, collection, environment)) if (used.Add(name)) order.Add(name);
            foreach (var capture in request.Captures.Where(capture => capture.Enabled)) captured.Add(capture.Variable.Trim());
        }
        var defined = new HashSet<string>(columns, StringComparer.Ordinal);
        foreach (var variable in collection.Variables.Concat(environment?.Variables ?? []).Where(variable => variable.Enabled)) defined.Add(variable.Key.Trim());
        return new ApiDataRunUsage(used, columns, order.Where(name => !defined.Contains(name) && !captured.Contains(name)).ToArray());
    }

    /// <summary>
    /// The variables a request uses, generated ones such as <c>{{$guid}}</c> left out, followed through the values of the
    /// collection's and environment's variables that refer to others.
    /// </summary>
    public static IReadOnlyList<string> NamesUsedBy(ApiRequest request, ApiCollection collection, ApiEnvironment? environment)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Collect(JsonSerializer.Serialize(request, Flat));
        if (request.Auth.Kind == AuthKind.Inherit) Collect(JsonSerializer.Serialize(collection.Auth, Flat));
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var variable in collection.Variables.Concat(environment?.Variables ?? []).Where(variable => variable.Enabled)) values[variable.Key.Trim()] = variable.Value;
        for (var i = 0; i < names.Count; i++)
            if (values.TryGetValue(names[i], out var value)) Collect(value);
        return names;

        void Collect(string text)
        {
            if (!text.Contains("{{", StringComparison.Ordinal)) return;
            foreach (Match match in Placeholder().Matches(text))
            {
                var name = match.Groups["name"].Value.Trim();
                // A match across two JSON strings holds their quotes: it is not a name anyone typed.
                if (name.Length == 0 || name[0] == '$' || name.Contains('"', StringComparison.Ordinal)) continue;
                if (seen.Add(name)) names.Add(name);
            }
        }
    }

    [GeneratedRegex(@"\{\{(?<name>[^{}]+)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
