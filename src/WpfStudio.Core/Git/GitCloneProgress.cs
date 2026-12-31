using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Git;

/// <summary>How far a clone is, from a line that <c>git clone --progress</c> writes.</summary>
/// <param name="Text">What to show, such as "Receiving objects, 12.40 MiB | 6.10 MiB/s".</param>
/// <param name="Percent">Of the whole clone, 0 to 100.</param>
public sealed partial record GitCloneProgress(string Text, double Percent)
{
    // Where each stage starts and ends in the whole. Receiving is most of the time over a network.
    private static readonly (string Name, double Start, double End)[] Stages =
    [
        ("Counting objects", 0, 2),
        ("Compressing objects", 2, 5),
        ("Receiving objects", 5, 75),
        ("Resolving deltas", 75, 85),
        ("Updating files", 85, 100),
    ];

    public static GitCloneProgress? Parse(string line)
    {
        var match = StageLine().Match(line);
        if (!match.Success) return null;
        var stage = Stages.FirstOrDefault(known => known.Name == match.Groups["stage"].Value);
        if (stage.Name is null) return null;
        var done = double.Parse(match.Groups["percent"].ValueSpan, CultureInfo.InvariantCulture) / 100;
        var detail = match.Groups["detail"].Value;
        return new(stage.Name + (detail.Length > 0 ? ", " + detail : ""), stage.Start + done * (stage.End - stage.Start));
    }

    [GeneratedRegex(@"^(?:remote: )?(?<stage>[A-Z][a-z]+ [a-z]+):\s+(?<percent>\d+)% \(\d+/\d+\)(?:, (?<detail>[^,]*?B[^,]*?))?(?:, done\.?)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex StageLine();
}
