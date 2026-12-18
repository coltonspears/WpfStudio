using System.Globalization;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Testing;

/// <summary>
/// The variables of one pass of a data run. From lowest to highest: the collection's variables, the environment's
/// (with what earlier passes captured into it, as a run without data keeps them), this row's values, and what this
/// pass's own requests captured. So a row's value beats the environment's, and a value a request of this same pass
/// captured beats the row's, as a capture beats the environment after a single send. Each pass starts again from its
/// own row.
/// </summary>
internal sealed class ApiDataRunPass
{
    private readonly ApiDataRunFile _file;
    private readonly HashSet<string> _captured = new(StringComparer.Ordinal);

    public ApiDataRunPass(ApiDataRunFile file, ApiDataRunRow row)
    {
        _file = file;
        Row = row;
        var column = file.ExpectedStatusIndex;
        if (column >= 0 && row.Values[column]?.Trim() is { Length: > 0 } expected)
        {
            ExpectedStatusColumn = file.Columns[column];
            // A single code is compared exactly; a list or a class such as 2xx is one of.
            var single = int.TryParse(expected, NumberStyles.None, CultureInfo.InvariantCulture, out _);
            ExpectedStatus = new ResponseTest { Subject = TestSubject.Status, Operator = single ? TestOperator.Equals : TestOperator.OneOf, Expected = expected };
        }
    }

    public ApiDataRunRow Row { get; }
    /// <summary>The status this row expects, from the expectedStatus column, or null when the file has none or the row leaves it empty.</summary>
    public ResponseTest? ExpectedStatus { get; }
    public string ExpectedStatusColumn { get; } = "";

    /// <summary>
    /// The environment a request of this pass is sent with: the run's own, then the row's values on top, except those a
    /// request of this pass has captured since. Without an environment, captures go into the collection's variables,
    /// which the row would otherwise hide. Values of secret-looking columns are secrets, so test results show their name.
    /// </summary>
    public ApiEnvironment Environment(ApiEnvironment? environment)
    {
        var variables = new List<KeyValue>((environment?.Variables.Count ?? 0) + _file.Columns.Count);
        if (environment is not null) variables.AddRange(environment.Variables);
        for (var i = 0; i < _file.Columns.Count; i++)
        {
            var name = _file.Columns[i];
            if (Row.Values[i] is not { } value || _captured.Contains(name)) continue;
            variables.Add(new KeyValue(name, value) { Secret = ApiDataRunFile.LooksSecret(name) });
        }
        return new ApiEnvironment { Id = environment?.Id ?? "", Name = environment?.Name ?? "", Variables = variables };
    }

    public void Captured(string name) => _captured.Add(name);

    /// <summary>The expectedStatus check, worded so it reads apart from the request's own tests.</summary>
    public TestResult? CheckStatus(ApiResponse response, VariableResolver variables)
    {
        if (ExpectedStatus is null) return null;
        var result = ResponseChecks.Evaluate(new ApiRequest { Tests = [ExpectedStatus] }, response, variables).Tests[0];
        return result with { Description = $"{result.Description} (data file's {ExpectedStatusColumn} column)" };
    }
}
