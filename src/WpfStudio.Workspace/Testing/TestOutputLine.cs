using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.Workspace.Testing;

/// <summary>A test a run has just finished, as its output names it: by its full name with the arguments, or by a title of its own.</summary>
public sealed record FinishedTest(string Title, TestOutcome Outcome, TimeSpan Duration);

/// <summary>A test host that does nothing until a debugger has attached to it.</summary>
public sealed record WaitingTestHost(int ProcessId, string Name)
{
    /// <summary>Hosts for .NET Framework carry its version in their name: testhost.net48.x86.</summary>
    public bool IsNetFramework => Name.Contains(".net4", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads the lines <c>dotnet test</c> prints while it runs, which say what finished long before the results file does.</summary>
public static partial class TestOutputLine
{
    /// <summary>A finished test as <c>--logger "console;verbosity=normal"</c> prints it in English, or null for any other line.</summary>
    public static FinishedTest? ParseResult(string line)
    {
        if (Result().Match(line) is not { Success: true } match) return null;
        var outcome = match.Groups["outcome"].Value switch { "Passed" => TestOutcome.Passed, "Skipped" => TestOutcome.Skipped, _ => TestOutcome.Failed };
        var duration = TimeSpan.Zero;
        foreach (Match part in Duration().Matches(match.Groups["duration"].Value))
        {
            double value = double.Parse(part.Groups["value"].Value, CultureInfo.InvariantCulture);
            duration += part.Groups["unit"].Value switch { "h" => TimeSpan.FromHours(value), "m" => TimeSpan.FromMinutes(value), "s" => TimeSpan.FromSeconds(value), _ => TimeSpan.FromMilliseconds(value) };
        }
        return new(match.Groups["title"].Value, outcome, duration);
    }

    /// <summary>The test host that waits for a debugger because <c>VSTEST_HOST_DEBUG</c> is set, or null for any other line.</summary>
    public static WaitingTestHost? ParseWaitingHost(string line) =>
        WaitingHost().Match(line) is { Success: true } match && int.TryParse(match.Groups["id"].Value, CultureInfo.InvariantCulture, out int id) ? new(id, match.Groups["name"].Value) : null;

    [GeneratedRegex(@"^\s{1,4}(?<outcome>Passed|Failed|Skipped) (?<title>\S.*?)(?: \[(?<duration>[^\[\]]*)\])?$")]
    private static partial Regex Result();

    [GeneratedRegex(@"(?<value>\d+(?:\.\d+)?)\s*(?<unit>ms|h|m|s)")]
    private static partial Regex Duration();

    // VSTest prints the line on its own; Microsoft.Testing.Platform puts "Waiting for debugger to attach..." before it.
    [GeneratedRegex(@"^\s*(?:Waiting for debugger to attach\.\.\. )?Process Id: (?<id>\d+), Name: (?<name>\S+)")]
    private static partial Regex WaitingHost();
}
